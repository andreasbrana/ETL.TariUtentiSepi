using System;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using ETL.TariUtentiSepi.Classi;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private const string LottoStaging = "20260812";

        private void VerificaP203()
        {
            VerificaStrutturaStaging();
            Carica("P2.03 - Snapshot di riferimento", "20260811", "A", 3, 1);
            VerificaIsolamentoStaging();
            VerificaContrattoPrecedente();

            foreach (string procedura in new[] { "CaricaStaging", "VerificaStaging" })
            {
                VerificaDiniego(_db.Utente, "tari_utenti_sepi." + procedura, LottoStaging, "B",
                    "staging fallito (errore SQL 229)", "P2.03");
                VerificaPrimaDellaPreparazione();
            }

            foreach (var (caso, modifica) in new[]
            {
                ("Riga mancante", "DELETE FROM #UtenzeSepi WHERE progressivo = 2;"),
                ("Salto a parità di conteggio", "UPDATE #UtenzeSepi SET progressivo = 4 WHERE progressivo = 2;"),
                ("GUID estraneo", "UPDATE #UtenzeSepi SET id_esecuzione = NEWID() WHERE progressivo = 2;"),
                ("Transazione estranea", "UPDATE #UtenzeSepi SET id_transazione = -1 WHERE progressivo = 2;")
            })
            {
                ConVarianteStaging(modifica, () =>
                {
                    VerificaInvarianza("P2.03 - " + caso, LottoStaging, Csv("B", 3),
                        "staging fallito (errore SQL 51015)", riepilogo: "categoria=Caricamento", correggere: true);
                    VerificaPrimaDellaPreparazione();
                });
            }

            ConVarianteStaging("UPDATE #UtenzeSepi SET progressivo = 1 WHERE progressivo = 2;", () =>
            {
                VerificaInvarianza("P2.03 - Progressivo duplicato", LottoStaging, Csv("B", 3),
                    "staging fallito (errore SQL 2627)", riepilogo: "categoria=Caricamento", correggere: true);
                VerificaPrimaDellaPreparazione();
            });

            VerificaManifestDuranteStaging();
            VerificaLimiteStaging();
            VerificaGruppiStaging();
            VerificaRilascio();
        }

        // Il DBA confronta i metadati reali della risorsa incorporata col DDL di destinazione.
        private void VerificaStrutturaStaging()
        {
            var sql = new ProcedureSql("tari_utenti_sepi", _db.Amministrazione);
            using (var crea = sql.CreaStaging())
                crea.ExecuteNonQuery();
            try
            {
                if ((int)_db.Valore(@"SELECT COUNT(*) FROM sys.columns u
                    JOIN tempdb.sys.columns s ON s.name COLLATE DATABASE_DEFAULT = u.name
                    WHERE u.object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
                    AND s.object_id = OBJECT_ID(N'tempdb..#UtenzeSepi')
                    AND u.system_type_id = s.system_type_id AND u.max_length = s.max_length
                    AND u.precision = s.precision AND u.scale = s.scale AND u.is_nullable = s.is_nullable
                    AND ISNULL(u.collation_name, '') = ISNULL(s.collation_name, '') COLLATE DATABASE_DEFAULT") != 30)
                    throw new InvalidDataException("Staging e UTENTI hanno colonne incompatibili.");
            }
            finally
            {
                _db.Esegue("DROP TABLE #UtenzeSepi");
            }
            Superato("P2.03 - Tipi, lunghezze, nullabilità e collation dei 30 campi");
        }

        private void VerificaIsolamentoStaging()
        {
            var configurazione = new Configurazione(Ini);
            if (!configurazione.Legge(out _))
                throw new InvalidDataException("Configurazione dello staging non disponibile.");
            using var prima = configurazione.Accesso.ApreConnessione();
            using var seconda = configurazione.Accesso.ApreConnessione();
            const string verifica = "SELECT OBJECT_ID(N'tempdb..#UtenzeSepi')";
            const string prepara = "EXEC tari_utenti_sepi.PreparaCaricamento '11111111-1111-1111-1111-111111111111', 3";
            using var transazione = prima.BeginTransaction();
            var sql = new ProcedureSql("tari_utenti_sepi", prima, transazione);
            sql.AcquisisciBlocco(LottoStaging);
            RifiutaComando(prima, prepara, 51014, transazione);
            using (var crea = sql.CreaStaging())
                crea.ExecuteNonQuery();
            using (var locale = new SqlCommand(verifica, prima, transazione))
            using (var remota = new SqlCommand(verifica, seconda))
                if (locale.ExecuteScalar() is not int || remota.ExecuteScalar() != DBNull.Value)
                    throw new InvalidDataException("Staging non isolato per sessione.");
            Superato("P2.03 - Staging locale invisibile alla seconda sessione con lo stesso login");

            RifiutaComando(prima, prepara, 51015, transazione);
            if (sql.ContaUtenti() != 3)
                throw new InvalidDataException("Preparazione eseguita senza staging valido.");
            transazione.Rollback();
            using var dopo = new SqlCommand(verifica, prima);
            if (dopo.ExecuteScalar() != DBNull.Value)
                throw new InvalidDataException("Tabella temporanea ancora presente dopo il rollback.");
            _db.VerificaCaricamento("20260811", "A", 3, 1);
            Superato("P2.03 - Staging assente o vuoto, preparazione impedita e rollback della temporanea");
        }

        private void VerificaContrattoPrecedente()
        {
            _db.Esegue("ALTER PROCEDURE tari_utenti_sepi.VerificaInstallazione AS SELECT 203");
            try
            {
                VerificaInvarianza("P2.03 - Procedure di P2.03 rilevate prima della lettura", LottoStaging,
                    Csv("B", 3), "procedure incompatibili con P2.04", riepilogo: "categoria=Connessione lette=0");
            }
            finally
            {
                _db.Esegue(File.ReadAllText(Path.Combine("Database", "DDL", "CreazioneStoredProcedure.sql")));
            }
        }

        // Solo nel database effimero. Iniettare il guasto alla fine della vera procedura
        // di caricamento senza esporre opzioni di test nell'eseguibile o nell'INI.
        private void ConVarianteStaging(string istruzioni, Action prova)
        {
            const string nome = "tari_utenti_sepi.CaricaStaging";
            string definizione = (string)_db.Valore($"SELECT OBJECT_DEFINITION(OBJECT_ID(N'{nome}'))");
            // SQL Server può memorizzare CREATE anche dopo un CREATE OR ALTER.
            int inizio = definizione.IndexOf(nome, StringComparison.Ordinal);
            if (inizio < 0)
                throw new InvalidDataException("Nome di CaricaStaging inatteso.");
            string originale = "ALTER PROCEDURE " + definizione.Substring(inizio);
            int fine = originale.LastIndexOf("END;", StringComparison.Ordinal);
            if (fine < 0)
                throw new InvalidDataException("Definizione di CaricaStaging inattesa.");
            _db.Esegue(originale.Insert(fine, istruzioni + "\n"));
            try { prova(); }
            finally { _db.Esegue(originale); }
        }

        private void VerificaPrimaDellaPreparazione()
        {
            string finale = UltimoEvento(LeggeLog());
            if (!finale.Contains("copia_ms=") || finale.Contains("preparazione_ms="))
                throw new InvalidDataException("Fasi del caricamento inattese dopo il rifiuto dello staging.");
        }

        private void VerificaManifestDuranteStaging()
        {
            string ini = File.ReadAllText(Ini);
            const string risorsa = "DECLARE @risorsa nvarchar(255) = N'P2.03:Staging', @esito int;";
            try
            {
                File.WriteAllText(Ini, ini.Replace("[AGGIORNAMENTI]", "[AGGIORNAMENTI]\nmodalita_consegna=solo_csv"));
                PreparaCsv(LottoStaging, Csv("B", 100));
                string file = Path.Combine(_cartella, $"test_{LottoStaging}_sepi.csv");
                File.Delete(file + ".manifest");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
                ConVarianteStaging(risorsa + @"
                    EXEC @esito = sys.sp_getapplock @Resource = @risorsa, @DbPrincipal = 'public',
                        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
                    IF @esito < 0 THROW 51017, 'Attesa del collaudo scaduta', 1;", () =>
                    VerificaAttesaConsegna("Manifest tardivo durante lo staging", "manifest arrivato dopo l'inizio",
                        () => File.WriteAllText(file + ".manifest", Manifest(LottoStaging, File.ReadAllBytes(file), 100)),
                        risorsa));
                VerificaPrimaDellaPreparazione();
            }
            finally { File.WriteAllText(Ini, ini); }
        }

        private void VerificaLimiteStaging()
        {
            string ini = File.ReadAllText(Ini);
            try
            {
                File.WriteAllText(Ini, ini + "\ntimeout_copia_secondi=2\n");
                ConVarianteStaging("WAITFOR DELAY '00:00:15';", () =>
                {
                    var tempo = Stopwatch.StartNew();
                    VerificaInvarianza("P2.03 - Timeout nello staging", LottoStaging, Csv("B", 3),
                        "timeout operazione=copia", riepilogo: "categoria=Caricamento");
                    VerificaTimeout(tempo, "copia", 2, soloStaging: true);
                });
                VerificaRilascio();

                // I due ritardi singolarmente sono inferiori al limite, la somma lo supera.
                File.WriteAllText(Ini, ini + "\ntimeout_copia_secondi=4\n");
                _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.attesa_finale ON tari_utenti_sepi.UTENTI
                    AFTER INSERT AS WAITFOR DELAY '00:00:03';");
                try
                {
                    ConVarianteStaging("WAITFOR DELAY '00:00:02';", () =>
                    {
                        var tempo = Stopwatch.StartNew();
                        VerificaInvarianza("P2.03 - Limite condiviso tra staging e copia finale", LottoStaging,
                            Csv("B", 3), "timeout operazione=copia", riepilogo: "categoria=Caricamento");
                        VerificaTimeout(tempo, "copia", 4);
                    });
                }
                finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.attesa_finale"); }
            }
            finally { File.WriteAllText(Ini, ini); }
            VerificaRilascio();
        }

        private void VerificaGruppiStaging()
        {
            _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.gruppi ON tari_utenti_sepi.UTENTI AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    DECLARE @totale int = (SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI);
                    IF NOT EXISTS (SELECT 1 FROM inserted HAVING
                        (@totale = 10000 AND COUNT(*) = 10000 AND MIN(codice_soggetto) = 'B0000001' AND MAX(codice_soggetto) = 'B0010000') OR
                        (@totale = 20000 AND COUNT(*) = 10000 AND MIN(codice_soggetto) = 'B0010001' AND MAX(codice_soggetto) = 'B0020000') OR
                        (@totale = 20001 AND COUNT(*) = 1 AND MIN(codice_soggetto) = 'B0020001'))
                        THROW 51018, 'Gruppo inatteso', 1;
                END;");
            _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.pulizia ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI
                AFTER INSERT AS IF OBJECT_ID(N'tempdb..#UtenzeSepi') IS NOT NULL
                    THROW 51019, 'Staging non rilasciato', 1;");
            try
            {
                Carica("P2.03 - Rilancio, trigger su gruppi 10000, 10000, 1 e rilascio prima del registro",
                    LottoStaging, "B", 20001, 2);
            }
            finally
            {
                _db.Esegue("DROP TRIGGER tari_utenti_sepi.gruppi, tari_utenti_sepi.pulizia");
            }
        }
    }
}
