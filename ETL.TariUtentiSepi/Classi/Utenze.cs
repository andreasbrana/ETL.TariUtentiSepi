using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ETL.TariUtentiSepi.Classi
{
    #region Classe Utenze
    /// <summary>
    /// Classe delle Utenze.
    /// </summary>
    internal partial class Utenze : IUtenze
    {
        #region Campi
        // Aggiornamento da elaborare
        private readonly string _aggiornamento;

        // Database dell'applicazione
        private readonly IDatabase _database;
        private readonly Esecuzione _esecuzione;
        private readonly Action<SqlTransaction> _conferma;

        private string SchemaSql => "[" + _database.Configurazione.SchemaTari.Replace("]", "]]") + "]";
        private string TabellaUtenti => SchemaSql + ".[UTENTI]";
        private string Registro => SchemaSql + ".[UTENTI_AGGIORNAMENTI]";

        // Mappa tra nome colonna CSV e nome colonna database.
        private Dictionary<string, (string NomeSql, Type Tipo, int LunghezzaMassima)> _mappaColonne;

        // Tabella dati in cui caricare i dati letti dal file CSV.
        private DataTable _tabellaDati;

        // Indica che l'intero CSV è stato letto e validato senza errori.
        private bool _datiValidati;
        private (string File, long Dimensione, DateTime Modifica)? _soloCsv;

        // Transazione SQL in uso.
        private SqlTransaction _transazione;
        #endregion

        #region Metodi

        #region Costruttore
        /// <summary>
        /// Costruttore della classe Utenze.
        /// </summary>
        public Utenze(IDatabase database, string aggiornamento, Esecuzione esecuzione)
            : this(database, aggiornamento, esecuzione, transazione => transazione.Commit()) { }

        internal Utenze(IDatabase database, string aggiornamento, Esecuzione esecuzione, Action<SqlTransaction> conferma)
        {
            _esecuzione = esecuzione ?? throw new ArgumentNullException(nameof(esecuzione));
            _conferma = conferma ?? throw new ArgumentNullException(nameof(conferma));

            // Inizializza il database
            _database = database;

            // Inizializza l'aggiornamento
            _aggiornamento = aggiornamento;

            // Definisce la mappa tra nome colonna CSV e nome colonna database.
            DefinisceMappaColonne();

            // Crea la tabella dati.
            CreaTabellaDati();
        }
        #endregion

        #region CancellaDati
        /// <summary>
        /// Cancella i dati esistenti nel database prima di inserire quelli nuovi, per garantire che i dati siano sovrascritti correttamente.
        /// </summary>
        private void CancellaDati()
        {
            int limite = _database.Configurazione.Accesso.TimeoutPreparazioneSecondi;
            var tempo = Stopwatch.StartNew();
            try
            {
                using SqlCommand comando = new($"{SchemaSql}.[PreparaCaricamento]", _database.Connessione, _transazione)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = limite
                };
                comando.ExecuteNonQuery();
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("preparazione", limite, tempo, causa);
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"preparazione del caricamento fallita ({ErroreProcedura.Descrive(causa)})", causa);
            }
            finally
            {
                _esecuzione.PreparazioneMs = tempo.ElapsedMilliseconds;
            }
        }
        #endregion

        #region CreaTabellaDati
        private void CreaTabellaDati()
        {
            _tabellaDati = new DataTable();
            foreach (var campo in _mappaColonne)
            {
                DataColumn colonna = _tabellaDati.Columns.Add(campo.Key, campo.Value.Tipo);
                if (colonna.DataType == typeof(string))
                    colonna.MaxLength = campo.Value.LunghezzaMassima;
                colonna.AllowDBNull = campo.Key != Inizio;
            }
        }
        #endregion

        #region DefinisceMappaColonne
        private const string Inizio = "Data inizio occupazione";
        private const string Fine = "Data fine occupazione";

        private void DefinisceMappaColonne()
        {
            static (string, Type, int) Testo(string nomeSql, int limite) => (nomeSql, typeof(string), limite);

            _mappaColonne = new(StringComparer.OrdinalIgnoreCase)
            {
                { "Codice soggetto", Testo("codice_soggetto", 8) },
                { "Cognome/Denominazione", Testo("cognome_denominazione", 128) },
                { "Nome", Testo("nome", 64) },
                { "Codice Fiscale", Testo("codice_fiscale", 32) },
                { "Partita IVA", Testo("partita_iva", 16) },
                { "Indirizzo residenza", Testo("indirizzo_residenza", 128) },
                { "Comune residenza", Testo("comune_residenza", 64) },
                { "CAP residenza", Testo("cap_residenza", 16) },
                { "Provincia residenza", Testo("provincia_residenza", 4) },
                { "U.I.", Testo("ui", 16) },
                { "Specie", Testo("specie", 16) },
                { "Denominazione via", Testo("denominazione_via", 64) },
                { "Civico", Testo("civico", 8) },
                { "Bis", Testo("bis", 16) },
                { "CAP U.I.", Testo("cap_ui", 16) },
                { "Domestica/Non domestica", Testo("domestica_non_domestica", 4) },
                { Inizio, ("data_inizio_occupazione", typeof(DateTime), -1) },
                { Fine, ("data_fine_occupazione", typeof(DateTime), -1) },
                { "Codice tessera", Testo("codice_tessera", 32) },
                { "Tessera piattaforma", Testo("tessera_piattaforma", 32) },
                { "Codice via", Testo("codice_via", 8) },
                { "Categoria", Testo("categoria", 8) },
                { "SubCategoria", Testo("sub_categoria", 8) },
                { "Descrizione categoria", Testo("descrizione_categoria", 64) },
                { "Foglio", Testo("foglio", 8) },
                { "Numero", Testo("numero", 8) },
                { "Subalterno", Testo("subalterno", 8) },
                { "NCF", ("ncf", typeof(short), -1) },
                { "Fonte aggiornamento NCF", Testo("fonte_aggiornamento_ncf", 32) },
                { "Superficie", ("superficie", typeof(decimal), -1) }
            };
        }
        #endregion

        // Evita conversioni implicite verso le vecchie colonne testuali durante SqlBulkCopy.
        private void VerificaSchemaUtenti()
        {
            const string sql = @"SELECT COUNT(*) FROM sys.columns
                WHERE object_id = OBJECT_ID(@tabella, N'U') AND is_computed = 0 AND (
                    (name = N'ncf' AND user_type_id = TYPE_ID(N'smallint') AND is_nullable = 1)
                    OR (name = N'superficie' AND user_type_id = TYPE_ID(N'decimal')
                        AND [precision] = 10 AND [scale] = 2 AND is_nullable = 1)
                    OR (name = N'data_inizio_occupazione' AND user_type_id = TYPE_ID(N'date') AND is_nullable = 0)
                    OR (name = N'data_fine_occupazione' AND user_type_id = TYPE_ID(N'date') AND is_nullable = 1)
                )";
            using SqlCommand comando = new(sql, _database.Connessione, _transazione);
            comando.Parameters.Add("@tabella", SqlDbType.NVarChar, 300).Value = TabellaUtenti;
            if ((int)comando.ExecuteScalar() != 4)
                throw new ErroreProcedura("tipi o nullabilità incompatibili in UTENTI, verificare la migrazione P0.09");
        }

        #region InserisceDati
        /// <summary>
        /// Inserisce i nuovi dati utilizzando la copia massiva (SqlBulkCopy) per ottimizzare le prestazioni.
        /// </summary>
        private void InserisceDati()
        {
            int limite = _database.Configurazione.Accesso.TimeoutCopiaSecondi;
            var tempo = Stopwatch.StartNew();
            try
            {
                // Senza ALTER sulla tabella non è consentito saltare vincoli o trigger.
                const SqlBulkCopyOptions opzioni = SqlBulkCopyOptions.KeepNulls |
                    SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.FireTriggers;
                using SqlBulkCopy copia = new(_database.Connessione, opzioni, _transazione);
                copia.DestinationTableName = TabellaUtenti;
                // Tutti i batch partecipano alla stessa transazione esterna.
                copia.BatchSize = 10000;
                copia.BulkCopyTimeout = limite;
                foreach (var colonna in _mappaColonne)
                    copia.ColumnMappings.Add(colonna.Key, colonna.Value.NomeSql);

                copia.WriteToServer(_tabellaDati);
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("copia", limite, tempo, causa);
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"inserimento dati fallito ({ErroreProcedura.Descrive(causa)})", causa);
            }
            finally
            {
                _esecuzione.CopiaMs = tempo.ElapsedMilliseconds;
            }
        }
        #endregion

        #region Riconciliazione
        private int VerificaRigheCaricate()
        {
            using SqlCommand comando = new($"SELECT COUNT_BIG(*) FROM {TabellaUtenti}",
                _database.Connessione, _transazione);
            long presenti = (long)comando.ExecuteScalar();
            int attese = _tabellaDati.Rows.Count;
            if (presenti != attese)
                throw new ErroreProcedura(
                    $"riconciliazione UTENTI fallita per il lotto {_aggiornamento}, attese={attese}, presenti={presenti}");

            return (int)presenti;
        }

        private void InserisceDatiAggiornamento(int cardinalita, Guid esecuzione)
        {
            try
            {
                string sql = $@"INSERT INTO {Registro} (aggiornamento, cardinalita, id_esecuzione)
                                VALUES (@aggiornamento, @cardinalita, @esecuzione)";
                using SqlCommand comando = new(sql, _database.Connessione, _transazione);
                comando.Parameters.Add("@aggiornamento", SqlDbType.Char, 8).Value = _aggiornamento;
                comando.Parameters.Add("@cardinalita", SqlDbType.Int).Value = cardinalita;
                comando.Parameters.Add("@esecuzione", SqlDbType.UniqueIdentifier).Value = esecuzione;
                comando.ExecuteNonQuery();
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"aggiornamento registro fallito ({ErroreProcedura.Descrive(causa)})", causa);
            }
        }

        private void VerificaRegistrazione(int cardinalita, Guid esecuzione)
        {
            // Una SELECT separata osserva anche gli effetti di eventuali trigger.
            string sql = $"SELECT cardinalita, id_esecuzione FROM {Registro} WHERE aggiornamento = @aggiornamento";
            using SqlCommand comando = new(sql, _database.Connessione, _transazione);
            comando.Parameters.Add("@aggiornamento", SqlDbType.Char, 8).Value = _aggiornamento;
            using SqlDataReader lettore = comando.ExecuteReader();
            if (!lettore.Read() || lettore.IsDBNull(0) || lettore.GetInt32(0) != cardinalita ||
                lettore.IsDBNull(1) || lettore.GetGuid(1) != esecuzione || lettore.Read())
                throw new ErroreProcedura(
                    $"riconciliazione registro fallita per il lotto {_aggiornamento}, attesa una registrazione con cardinalità {cardinalita}");
        }
        #endregion

        #region Conversione dei campi CSV
        // AllowThousands da solo ammetterebbe anche raggruppamenti irregolari, ad esempio 12.34.
        private static readonly Regex NumeroItaliano = new(
            @"\A(?:[0-9]+|[0-9]{1,3}(?:\.[0-9]{3})+)(?:,[0-9]{1,2})?\z",
            RegexOptions.CultureInvariant);

        private static object LeggeNumero(string testo, string campo, long riga)
        {
            testo = testo.Trim();
            if (testo.Length == 0)
                return DBNull.Value;

            const NumberStyles stile = NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands;
            if (!NumeroItaliano.IsMatch(testo) ||
                !decimal.TryParse(testo, stile, CultureInfo.GetCultureInfo("it-IT"), out decimal numero))
                throw new ErroreProcedura($"riga CSV {riga}: formato o intervallo non valido per '{campo}'");

            // Anche 0,00 è un indicatore di dato assente per entrambi i campi.
            if (numero == 0m)
                return DBNull.Value;

            if (campo == "NCF")
            {
                if (testo.Contains(",") || numero > short.MaxValue)
                    throw new ErroreProcedura($"riga CSV {riga}: 'NCF' deve essere un intero da 1 a 32767");
                return (short)numero;
            }

            if (numero > 99999999.99m)
                throw new ErroreProcedura($"riga CSV {riga}: 'Superficie' fuori intervallo decimal(10,2)");
            return numero;
        }

        private static object LeggeCampo(DataColumn colonna, string testo, long riga)
        {
            string campo = colonna.ColumnName;
            if (campo == Inizio || campo == Fine)
            {
                if (campo == Fine && string.IsNullOrWhiteSpace(testo))
                    return DBNull.Value;
                if (testo.Length != 10 || !DateTime.TryParseExact(testo, "dd-MM-yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime data))
                    throw new ErroreProcedura($"riga CSV {riga}: '{campo}' richiede una data valida gg-MM-aaaa");
                return data;
            }

            if (campo == "NCF" || campo == "Superficie")
                return LeggeNumero(testo, campo, riga);

            // Per i quattro campi testuali restano in vigore le regole precedenti.
            if (campo is "Foglio" or "Numero" or "Subalterno" or "Fonte aggiornamento NCF")
            {
                testo = testo.Trim().TrimStart('0');
                if (testo.EndsWith(",00", StringComparison.Ordinal))
                    testo = testo.Substring(0, testo.Length - 3);
                if (testo.Length == 0)
                    return DBNull.Value;
            }

            // nvarchar(n) misura unità UTF-16, non caratteri visualizzati.
            if (testo.Length > colonna.MaxLength)
                throw new ErroreProcedura(
                    $"riga CSV {riga}: la colonna '{campo}' supera la lunghezza massima {colonna.MaxLength}");
            return testo;
        }
        #endregion

        #region OttieneDati
        /// <summary>
        /// Carica e valida integralmente il file CSV prima di renderlo disponibile al caricamento SQL.
        /// </summary>
        public void OttieneDati()
        {
            // Invalida anche un'eventuale acquisizione precedente se l'apertura del file fallisce.
            IniziaLettura();

            Configurazione configurazione = _database.Configurazione;
            string fileAggiornamento = Path.Combine(configurazione.PercorsoFilesAggiornamento,
                $"{configurazione.PrefissoFilesAggiornamento}{_aggiornamento}{configurazione.SuffissoFilesAggiornamento}{configurazione.EstensioneFilesAggiornamento}");
            try
            {
                // FileShare.Read consente altre letture, ma su Windows esclude scrittori e sostituzioni.
                using var csv = File.OpenRead(fileAggiornamento);
                _esecuzione.Fase = Fase.IntegritaSorgente;
                if (csv.Length == 0)
                    throw new ErroreProcedura("file CSV vuoto o privo di intestazione");
                int? stabilita = configurazione.StabilitaSoloCsvSecondi;
                using var controllo = ManifestCsv.Apre(fileAggiornamento, obbligatorio: !stabilita.HasValue);
                _esecuzione.ConManifest = controllo != null;
                var manifest = controllo == null ? null : ManifestCsv.Legge(controllo, _aggiornamento);
                long dimensione = csv.Length;
                DateTime modifica = File.GetLastWriteTimeUtc(fileAggiornamento);
                if (manifest != null)
                    manifest.VerificaDimensione(dimensione);
                else if (modifica <= DateTime.FromFileTimeUtc(0) ||
                    DateTime.UtcNow - modifica < TimeSpan.FromSeconds(stabilita.Value))
                    throw new ErroreProcedura("CSV non ancora stabile, riprovare al prossimo avvio");

                using SHA256 sha = manifest == null ? null : SHA256.Create();
                OttieneDati(csv, configurazione.CodificaCsv, configurazione.SeparatoreCsv[0],
                    configurazione.SeparatoreTerminaleCsv, sha);

                _esecuzione.Fase = Fase.IntegritaSorgente;
                if (csv.Position != dimensione || csv.Length != dimensione ||
                    File.GetLastWriteTimeUtc(fileAggiornamento) != modifica)
                    throw new ErroreProcedura("CSV modificato durante la lettura");
                if (manifest != null)
                    manifest.VerificaContenuto(sha.Hash, _esecuzione.Validate);
                else
                {
                    VerificaAssenzaManifest(fileAggiornamento);
                    _soloCsv = (fileAggiornamento, dimensione, modifica);
                }
            }
            catch (IOException causa) when ((causa.HResult & 0xFFFF) is 32 or 33)
            {
                AzzeraAcquisizione();
                _esecuzione.Fase = Fase.IntegritaSorgente;
                throw new ErroreProcedura("CSV occupato o in scrittura, riprovare al prossimo avvio", causa);
            }
            catch
            {
                AzzeraAcquisizione();
                throw;
            }
        }

        private static void VerificaAssenzaManifest(string file)
        {
            using var tardivo = ManifestCsv.Apre(file, obbligatorio: false);
            if (tardivo != null)
                throw new ErroreProcedura("manifest arrivato dopo l'inizio della lettura, verificare la consegna e riprovare");
        }

        // Durante l'attesa del blocco SQL il trasferimento può essere ripreso o completato.
        // In solo_csv il primo controllo di stabilità non autorizza a ignorare un manifest tardivo.
        private void RicontrollaSoloCsv()
        {
            if (!_soloCsv.HasValue)
                return;

            _esecuzione.Fase = Fase.IntegritaSorgente;
            var (file, dimensione, modifica) = _soloCsv.Value;
            try
            {
                using var csv = File.OpenRead(file);
                if (csv.Length != dimensione || File.GetLastWriteTimeUtc(file) != modifica)
                    throw new ErroreProcedura("CSV modificato dopo la lettura, verificare la consegna e riprovare");
                VerificaAssenzaManifest(file);
            }
            catch (Exception errore)
            {
                AzzeraAcquisizione();
                if (errore is IOException or UnauthorizedAccessException)
                    throw new ErroreProcedura("CSV non più disponibile o in scrittura dopo la lettura", errore);
                throw;
            }
        }

        // La lettura da Stream permette anche il collaudo con byte sintetici in memoria.
        internal void OttieneDati(Stream flusso, Encoding codifica, char separatoreCsv, bool separatoreTerminale,
            SHA256 sha = null)
        {
            IniziaLettura();

            try
            {
                using (StreamReader lettore = CreaLettoreCsv(flusso, codifica, sha))
                    OttieneDati(lettore, separatoreCsv, separatoreTerminale);
            }
            catch
            {
                AzzeraAcquisizione();
                throw;
            }
        }

        // Il proprietario del flusso ne mantiene la responsabilità del rilascio.
        private static StreamReader CreaLettoreCsv(Stream flusso, Encoding codifica, SHA256 sha)
        {
            if (flusso == null || !flusso.CanRead || !flusso.CanSeek)
                throw new ErroreProcedura("flusso CSV non leggibile o non posizionabile");

            if (codifica == null || (codifica.CodePage != 1252 && codifica.CodePage != 65001))
                throw new ErroreProcedura("codifica CSV non configurata o non supportata");

            // Verifica il BOM senza permettere a StreamReader di cambiare codifica.
            long posizione = flusso.Position;
            var prefisso = new byte[4];
            int letti = 0;
            while (letti < prefisso.Length)
            {
                int n = flusso.Read(prefisso, letti, prefisso.Length - letti);
                if (n == 0)
                    break;
                letti += n;
            }

            bool bomUtf8 = letti >= 3 && prefisso[0] == 0xEF && prefisso[1] == 0xBB && prefisso[2] == 0xBF;
            // UTF-32 LE condivide il prefisso di UTF-16 LE.
            bool bomNonSupportato =
                (letti >= 2 && ((prefisso[0] == 0xFF && prefisso[1] == 0xFE)
                    || (prefisso[0] == 0xFE && prefisso[1] == 0xFF)))
                || (letti >= 4 && prefisso[0] == 0x00 && prefisso[1] == 0x00
                    && prefisso[2] == 0xFE && prefisso[3] == 0xFF);

            if (bomNonSupportato || (bomUtf8 && codifica.CodePage != 65001))
                throw new ErroreProcedura("BOM del file CSV incompatibile con la codifica configurata");

            if (codifica.CodePage == 65001)
                VerificaFineUtf8(flusso, posizione, codifica);

            // Il solo BOM UTF-8 coerente con la configurazione viene consumato.
            flusso.Position = posizione + (bomUtf8 ? 3 : 0);

            // L'impronta comprende il BOM e gli stessi byte consegnati al decoder, senza riaprire il CSV.
            if (sha != null)
            {
                if (bomUtf8)
                    sha.TransformBlock(prefisso, 0, 3, prefisso, 0);
                flusso = new CryptoStream(flusso, sha, CryptoStreamMode.Read, leaveOpen: true);
            }
            return new StreamReader(flusso, codifica, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024, leaveOpen: sha == null);
        }

        // StreamReader su .NET Framework può ignorare i byte di un carattere incompleto a EOF.
        // Decodificare esplicitamente l'ultima sequenza, poi il chiamante riposiziona il flusso.
        private static void VerificaFineUtf8(Stream flusso, long inizio, Encoding codifica)
        {
            int quanti = (int)Math.Min(4, flusso.Length - inizio);
            if (quanti <= 0)
                return;

            flusso.Position = flusso.Length - quanti;
            using var lettore = new BinaryReader(flusso, Encoding.ASCII, leaveOpen: true);
            byte[] coda = lettore.ReadBytes(quanti);
            if (coda.Length != quanti)
                throw new ErroreProcedura("CSV incompleto durante il controllo della codifica");

            int primo = quanti - 1;
            while (primo > 0 && (coda[primo] & 0xC0) == 0x80)
                primo--;
            try
            {
                codifica.GetCharCount(coda, primo, quanti - primo);
            }
            catch (DecoderFallbackException)
            {
                throw new ErroreProcedura("sequenza UTF-8 incompleta o non valida alla fine del CSV");
            }
        }

        // Il TextReader consente di esercitare la stessa validazione con dati sintetici, senza accedere a SQL Server.
        internal void OttieneDati(TextReader lettore, char separatoreCsv, bool separatoreTerminale = false)
        {
            IniziaLettura();
            _esecuzione.Fase = Fase.Validazione;

            try
            {
                string rigaIntestazione = lettore.ReadLine();
                if (string.IsNullOrWhiteSpace(rigaIntestazione))
                    throw new ErroreProcedura("file CSV vuoto o privo di intestazione");

                string[] intestazione = SeparaCampi(rigaIntestazione, separatoreCsv, separatoreTerminale, 1);
                var indicePerNome = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < intestazione.Length; i++)
                {
                    string nomeColonna = intestazione[i].Trim();
                    if (nomeColonna.Length == 0)
                        throw new ErroreProcedura($"intestazione CSV: colonna senza nome in posizione {i + 1}");

                    if (indicePerNome.ContainsKey(nomeColonna))
                        throw new ErroreProcedura($"intestazione CSV: colonna duplicata in posizione {i + 1}");

                    indicePerNome.Add(nomeColonna, i);
                }

                foreach (DataColumn colonna in _tabellaDati.Columns)
                {
                    if (!indicePerNome.ContainsKey(colonna.ColumnName))
                        throw new ErroreProcedura(
                            $"nel file CSV manca la colonna attesa '{colonna.ColumnName}'");
                }

                // Dopo il controllo dei nomi ogni colonna in più è estranea al tracciato.
                if (intestazione.Length != _tabellaDati.Columns.Count)
                    throw new ErroreProcedura(
                        $"intestazione CSV: attese {_tabellaDati.Columns.Count} colonne, trovate {intestazione.Length}");

                string riga;
                long numeroRiga = 1;
                while ((riga = lettore.ReadLine()) != null)
                {
                    numeroRiga++;
                    if (string.IsNullOrWhiteSpace(riga))
                        continue;

                    _esecuzione.Lette++;
                    string[] campi = SeparaCampi(riga, separatoreCsv, separatoreTerminale, numeroRiga);

                    if (campi.Length != intestazione.Length)
                        throw new ErroreProcedura(
                            $"riga CSV {numeroRiga}: attesi {intestazione.Length} campi, trovati {campi.Length}");

                    DataRow rigaTabella = _tabellaDati.NewRow();
                    foreach (DataColumn colonna in _tabellaDati.Columns)
                        rigaTabella[colonna] = LeggeCampo(colonna, campi[indicePerNome[colonna.ColumnName]], numeroRiga);

                    // La data iniziale obbligatoria esclude anche i record di soli separatori o virgolette.
                    if (rigaTabella[Fine] is DateTime fine && fine < (DateTime)rigaTabella[Inizio])
                        throw new ErroreProcedura(
                            $"riga CSV {numeroRiga}: '{Fine}' precedente a '{Inizio}'");

                    _tabellaDati.Rows.Add(rigaTabella);
                    _esecuzione.Validate++;
                }

                VerificaPresenzaRecord();
                _datiValidati = true;
            }
            catch (DecoderFallbackException)
            {
                AzzeraAcquisizione();
                // Non riportare byte o valori personali nel messaggio diagnostico.
                throw new ErroreProcedura(
                    "sequenza di byte non valida per la codifica CSV configurata. Aggiornamento annullato");
            }
            catch
            {
                // Impedisce il riutilizzo di dati parziali o di una precedente acquisizione.
                AzzeraAcquisizione();
                throw;
            }
        }

        // Dialetto delimitato SEPi: una riga fisica per record e virgolette letterali.
        private static string[] SeparaCampi(string riga, char separatoreCsv, bool separatoreTerminale, long numeroRiga)
        {
            if (separatoreTerminale)
            {
                if (riga.Length == 0 || riga[riga.Length - 1] != separatoreCsv)
                    throw new ErroreProcedura(
                        $"riga CSV {numeroRiga}: separatore terminale obbligatorio assente");

                // Rimuove esattamente il delimitatore di fine riga, mai gli altri separatori.
                // Anche un ultimo campo informativo vuoto mantiene la propria posizione.
                riga = riga.Substring(0, riga.Length - 1);
            }

            return riga.Split(separatoreCsv);
        }

        private void IniziaLettura()
        {
            AzzeraAcquisizione();
            _esecuzione.Lette = _esecuzione.Validate = 0;
            _esecuzione.Fase = Fase.Lettura;
        }

        // In caso di errore conservare i contatori, anche quando si invalidano i dati.
        private void AzzeraAcquisizione()
        {
            _datiValidati = false;
            _soloCsv = null;
            _tabellaDati.Clear();
        }

        private void VerificaPresenzaRecord()
        {
            if (_tabellaDati == null || _tabellaDati.Rows.Count == 0)
                throw new ErroreProcedura("il flusso CSV non contiene record acquisibili. Aggiornamento annullato");
        }

        private void VerificaDatiValidati()
        {
            VerificaPresenzaRecord();

            if (!_datiValidati)
                throw new ErroreProcedura("il flusso CSV non è stato validato integralmente. Aggiornamento annullato");
        }
        #endregion

        #region Concorrenza
        private void AcquisisceBlocco(SqlTransaction transazione, bool verificaCommit = false)
        {
            const int limite = 10;
            string operazione = verificaCommit ? "verifica_commit_blocco" : "blocco";
            // Il nome del lock è binario. L'ID SQL identifica la stessa tabella anche
            // con grafie diverse dello schema e per lotti di date diverse.
            const string sql = @"
                DECLARE @id int = OBJECT_ID(@tabella, N'U');
                IF @id IS NULL THROW 51000, 'UTENTI non disponibile.', 1;
                DECLARE @risorsa nvarchar(255) = CONCAT(N'ETL.TariUtentiSepi:UTENTI:', @id);
                DECLARE @esito int;
                EXEC @esito = sys.sp_getapplock @Resource = @risorsa, @DbPrincipal = 'public',
                    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @millisecondi;
                SELECT @esito;";
            using SqlCommand comando = new(sql, transazione.Connection, transazione);
            comando.Parameters.Add("@tabella", SqlDbType.NVarChar, 300).Value = TabellaUtenti;
            comando.Parameters.Add("@millisecondi", SqlDbType.Int).Value = limite * 1000;
            var tempo = Stopwatch.StartNew();
            object esito;
            try
            {
                esito = comando.ExecuteScalar();
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                // Il comando può scadere prima che SQL restituisca il risultato di sp_getapplock.
                throw ErroreProcedura.PerTimeout(operazione, comando.CommandTimeout, tempo, causa);
            }
            if (esito is -1)
                throw ErroreProcedura.PerTimeout(operazione, limite, tempo);
            if (esito is not (0 or 1))
                throw new ErroreProcedura($"blocco di caricamento non acquisito per il lotto {_aggiornamento}");
        }

        private bool LottoGiaPubblicato()
        {
            // Le date yyyyMMdd si ordinano cronologicamente. La ricerca parte dal
            // lotto corrente per riconoscere prima un duplicato, anche storico.
            string sql = $@"SELECT TOP (1) aggiornamento FROM {Registro} WITH (UPDLOCK, HOLDLOCK)
                            WHERE aggiornamento >= @lotto ORDER BY aggiornamento";
            using SqlCommand comando = new(sql, _database.Connessione, _transazione);
            comando.Parameters.Add("@lotto", SqlDbType.Char, 8).Value = _aggiornamento;
            object lotto = comando.ExecuteScalar();
            if (lotto == null)
                return false;
            if (_aggiornamento.Equals(lotto))
                return true;

            _esecuzione.RecuperoLotto = Recupero.NonRipetere;
            throw new ErroreProcedura($"lotto {_aggiornamento} superato da un aggiornamento più recente");
        }
        #endregion

        #region VerificaCardinalita
        /// <summary>
        /// Quando configurato, confronta lo snapshot con la cardinalità dell'ultimo
        /// lotto acquisito, prima di qualsiasi modifica alla tabella UTENTI.
        /// </summary>
        private void VerificaCardinalita()
        {
            decimal? soglia = _database.Configurazione.RiduzioneMassimaCardinalitaPercentuale;
            if (!soglia.HasValue)
                return;

            string sql = $@"SELECT TOP (1) cardinalita
                            FROM {Registro}
                            ORDER BY data_ora DESC, aggiornamento DESC;";

            object precedente;
            using (SqlCommand comando = new SqlCommand(sql, _database.Connessione, _transazione))
                precedente = comando.ExecuteScalar();

            if (precedente == null)
            {
                // Un primo caricamento è ammesso solo in assenza di dati già pubblicati.
                string sqlPrimaAcquisizione = $@"SELECT CASE WHEN EXISTS
                    (SELECT 1 FROM {TabellaUtenti}) THEN 1 ELSE 0 END;";
                using (SqlCommand comando = new SqlCommand(sqlPrimaAcquisizione, _database.Connessione, _transazione))
                {
                    if (Convert.ToInt32(comando.ExecuteScalar()) != 0)
                        throw new ErroreProcedura(
                            "cardinalità di riferimento assente con dati già presenti in UTENTI. Aggiornamento annullato");
                }

                return;
            }

            // Non si usa una cardinalità storica nulla o zero come riferimento valido.
            if (!(precedente is int cardinalitaPrecedente) || cardinalitaPrecedente <= 0)
                throw new ErroreProcedura(
                    "cardinalità dell'ultimo aggiornamento non valida. Aggiornamento annullato");

            VerificaRiduzioneCardinalita(_tabellaDati.Rows.Count, cardinalitaPrecedente, soglia.Value);
        }

        internal static void VerificaRiduzioneCardinalita(int attuale, int precedente, decimal soglia)
        {
            if (attuale <= 0 || precedente <= 0 || soglia < 0m || soglia > 100m)
                throw new ErroreProcedura("parametri non validi per il controllo della cardinalità");

            // Il confronto tramite prodotti evita arrotondamenti e divisioni per zero.
            if (attuale < precedente && (precedente - attuale) * 100m > precedente * soglia)
                throw new ErroreProcedura(
                    $"riduzione di cardinalità oltre la soglia configurata: precedente={precedente}, attuale={attuale}, soglia={soglia}%");
        }
        #endregion

        #region SovrascriveDati
        /// <summary>
        /// Sovrascrive i dati nel database.
        /// </summary>
        public (EsitoImportazione Esito, int Cardinalita) SovrascriveDati()
        {
            VerificaDatiValidati();
            Guid esecuzione = _esecuzione.Id;
            int cardinalita = 0;
            bool commitAvviato = false, completata = false;
            Exception erroreCommit;
            SqlTransaction transazione = _database.Connessione.BeginTransaction();
            _transazione = transazione;
            try
            {
                try
                {
                    _esecuzione.Fase = Fase.Concorrenza;
                    AcquisisceBlocco(transazione);
                    if (LottoGiaPubblicato())
                    {
                        _esecuzione.RecuperoLotto = Recupero.NonRipetere;
                        transazione.Commit();
                        completata = true;
                        return (EsitoImportazione.GiaAcquisito, 0);
                    }

                    _esecuzione.Fase = Fase.Integrita;
                    VerificaSchemaRegistro();
                    VerificaSchemaUtenti();
                    VerificaCardinalita();
                    RicontrollaSoloCsv();
                    _esecuzione.Fase = Fase.Caricamento;
                    CancellaDati();
                    InserisceDati();
                    _esecuzione.Fase = Fase.Integrita;
                    cardinalita = VerificaRigheCaricate();
                    _esecuzione.Fase = Fase.Registro;
                    InserisceDatiAggiornamento(cardinalita, esecuzione);
                    _esecuzione.Fase = Fase.Integrita;
                    VerificaRegistrazione(cardinalita, esecuzione);
                    VerificaRigheCaricate();
                }
                catch (Exception erroreCaricamento)
                {
                    try
                    {
                        transazione.Rollback();
                        // SqlClient può tornare da Rollback senza inviare il comando se la
                        // sessione è già terminata. In tal caso manca il riscontro del server.
                        if (_database.Connessione.State != ConnectionState.Open ||
                            ErroreProcedura.SessioneInterrotta(erroreCaricamento))
                            throw new ErroreProcedura("sessione SQL interrotta, rollback non confermato");
                    }
                    catch (Exception erroreRollback)
                    {
                        string origine = _esecuzione.Categoria(erroreCaricamento);
                        _esecuzione.Fase = Fase.Rollback;
                        _esecuzione.Caricate = null;
                        _esecuzione.Annota("Rollback", erroreRollback);
                        throw new ErroreProcedura(
                            $"origine={origine} ({ErroreProcedura.Descrive(erroreCaricamento)}). Rollback non riuscito",
                            new AggregateException(erroreCaricamento, erroreRollback));
                    }
                    throw;
                }

                // Da qui in poi un errore non dimostra che SQL Server abbia annullato la scrittura.
                _esecuzione.Fase = Fase.Commit;
                _esecuzione.Caricate = null;
                commitAvviato = true;
                _conferma(transazione);
                // Una chiusura fallita dopo la risposta non rende incerto il commit.
                _esecuzione.Caricate = cardinalita;
                completata = true;
                return (EsitoImportazione.Importato, cardinalita);
            }
            catch (Exception errore) when (commitAvviato)
            {
                erroreCommit = errore;
            }
            finally
            {
                _transazione = null;
                _esecuzione.Rilascia(transazione, "RilascioTransazione", erroreInCorso: !completata);
            }

            // Solo l'assenza di una risposta al COMMIT richiede la rilettura.
            throw DiagnosticaCommit(esecuzione, cardinalita, erroreCommit);
        }
        #endregion

        #endregion
    }
    #endregion
}
