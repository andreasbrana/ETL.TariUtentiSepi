using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ETL.TariUtentiSepi.Classi
{
    // La tabella rimane privata. Il consumatore vede solo un lettore in avanti.
    internal sealed class RigheTrasformate
    {
        private readonly DataTable _dati;
        private readonly Esecuzione _tentativo;
        private readonly int _lettura;
        public int Conteggio => _dati.Rows.Count;

        internal RigheTrasformate(DataTable dati, Esecuzione tentativo)
        {
            _dati = dati;
            _tentativo = tentativo;
            _lettura = tentativo.Lettura;
        }

        internal void Verifica(Esecuzione tentativo)
        {
            if (_tentativo != tentativo || _lettura != tentativo.Lettura || Conteggio == 0 ||
                tentativo.Validate != Conteggio || tentativo.Lette != Conteggio)
                throw new ErroreProcedura("acquisizione assente, incompleta o superata");
        }

        public IDataReader Apri()
        {
            Verifica(_tentativo);
            return _dati.CreateDataReader();
        }
    }

    internal static class TrasformatoreSepi
    {
        private const string Inizio = "Data inizio occupazione";
        private const string Fine = "Data fine occupazione";

        private static DataTable NuovaTabella()
        {
            var tabella = new DataTable();
            void Aggiungi(string nome, Type tipo, int limite = -1)
            {
                DataColumn colonna = tabella.Columns.Add(nome, tipo);
                colonna.AllowDBNull = nome != Inizio;
                if (tipo == typeof(string))
                    colonna.MaxLength = limite;
            }

            Aggiungi("Codice soggetto", typeof(string), 8);
            Aggiungi("Cognome/Denominazione", typeof(string), 128);
            Aggiungi("Nome", typeof(string), 64);
            Aggiungi("Codice Fiscale", typeof(string), 32);
            Aggiungi("Partita IVA", typeof(string), 16);
            Aggiungi("Indirizzo residenza", typeof(string), 128);
            Aggiungi("Comune residenza", typeof(string), 64);
            Aggiungi("CAP residenza", typeof(string), 16);
            Aggiungi("Provincia residenza", typeof(string), 4);
            Aggiungi("U.I.", typeof(string), 16);
            Aggiungi("Specie", typeof(string), 16);
            Aggiungi("Denominazione via", typeof(string), 64);
            Aggiungi("Civico", typeof(string), 8);
            Aggiungi("Bis", typeof(string), 16);
            Aggiungi("CAP U.I.", typeof(string), 16);
            Aggiungi("Domestica/Non domestica", typeof(string), 4);
            Aggiungi(Inizio, typeof(DateTime));
            Aggiungi(Fine, typeof(DateTime));
            Aggiungi("Codice tessera", typeof(string), 32);
            Aggiungi("Tessera piattaforma", typeof(string), 32);
            Aggiungi("Codice via", typeof(string), 8);
            Aggiungi("Categoria", typeof(string), 8);
            Aggiungi("SubCategoria", typeof(string), 8);
            Aggiungi("Descrizione categoria", typeof(string), 64);
            Aggiungi("Foglio", typeof(string), 8);
            Aggiungi("Numero", typeof(string), 8);
            Aggiungi("Subalterno", typeof(string), 8);
            Aggiungi("NCF", typeof(short));
            Aggiungi("Fonte aggiornamento NCF", typeof(string), 32);
            Aggiungi("Superficie", typeof(decimal));
            return tabella;
        }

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

        public static RigheTrasformate Leggi(TextReader lettore, char separatoreCsv,
            bool separatoreTerminale, Esecuzione esecuzione)
        {
            var tabella = NuovaTabella();
            esecuzione.Fase = Fase.Validazione;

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

                foreach (DataColumn colonna in tabella.Columns)
                {
                    if (!indicePerNome.ContainsKey(colonna.ColumnName))
                        throw new ErroreProcedura(
                            $"nel file CSV manca la colonna attesa '{colonna.ColumnName}'");
                }

                // Dopo il controllo dei nomi ogni colonna in più è estranea al tracciato.
                if (intestazione.Length != tabella.Columns.Count)
                    throw new ErroreProcedura(
                        $"intestazione CSV: attese {tabella.Columns.Count} colonne, trovate {intestazione.Length}");

                string riga;
                long numeroRiga = 1;
                while ((riga = lettore.ReadLine()) != null)
                {
                    numeroRiga++;
                    if (string.IsNullOrWhiteSpace(riga))
                        continue;

                    esecuzione.Lette++;
                    string[] campi = SeparaCampi(riga, separatoreCsv, separatoreTerminale, numeroRiga);

                    if (campi.Length != intestazione.Length)
                        throw new ErroreProcedura(
                            $"riga CSV {numeroRiga}: attesi {intestazione.Length} campi, trovati {campi.Length}");

                    DataRow rigaTabella = tabella.NewRow();
                    foreach (DataColumn colonna in tabella.Columns)
                        rigaTabella[colonna] = LeggeCampo(colonna, campi[indicePerNome[colonna.ColumnName]], numeroRiga);

                    // La data iniziale obbligatoria esclude anche i record di soli separatori o virgolette.
                    if (rigaTabella[Fine] is DateTime fine && fine < (DateTime)rigaTabella[Inizio])
                        throw new ErroreProcedura(
                            $"riga CSV {numeroRiga}: '{Fine}' precedente a '{Inizio}'");

                    tabella.Rows.Add(rigaTabella);
                    esecuzione.Validate++;
                }

                if (tabella.Rows.Count == 0)
                    throw new ErroreProcedura("il flusso CSV non contiene record acquisibili. Aggiornamento annullato");
                return new RigheTrasformate(tabella, esecuzione);
            }
            catch (DecoderFallbackException)
            {
                throw new ErroreProcedura(
                    "sequenza di byte non valida per la codifica CSV configurata. Aggiornamento annullato");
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
    }
}
