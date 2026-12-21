using System;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ETL.TariUtentiSepi.Classi;
using Applicazione = it.pisa.comune.ambiente.sepi.ImportazioneUtenzeTari.Program;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private const string RegistroSql = "tari_utenti_sepi.UTENTI_AGGIORNAMENTI";

        private void VerificaP005Bis()
        {
            // Solo nel secondo database effimero, con uno storico anteriore a P0.05-bis.
            _db.Esegue($@"ALTER TABLE {RegistroSql} DROP COLUMN id_esecuzione;
                INSERT INTO tari_utenti_sepi.UTENTI (codice_soggetto, data_inizio_occupazione)
                SELECT codice, DATEFROMPARTS(2026, 1, 1) FROM (VALUES ('A1'), ('A2'), ('A3')) AS dati(codice);
                INSERT INTO {RegistroSql} (aggiornamento, cardinalita) VALUES ('20261201', 3);");
            VerificaInvarianza("Schema precedente senza migrazione", "20261202", Csv("B", 3),
                "verificare la migrazione P0.05-bis");

            string migrazione = File.ReadAllText(Path.Combine("Database", "Migrazioni", "P0.05-bis.sql"));
            string dataStorica = (string)_db.Valore($"SELECT CONVERT(varchar(33), data_ora, 126) FROM {RegistroSql}");
            _db.Esegue(migrazione);
            _db.Esegue(migrazione);
            if ((int)_db.Valore($@"SELECT COUNT(*) FROM {RegistroSql} WHERE aggiornamento = '20261201'
                AND id_esecuzione IS NULL AND cardinalita = 3 AND CONVERT(varchar(33), data_ora, 126) = '{dataStorica}'") != 1)
                throw new InvalidDataException("Storico alterato dalla migrazione.");
            VerificaInvarianza("Migrazione ripetibile e duplicato storico", "20261201", Csv("A", 3),
                "lotto già acquisito", 0);

            string utenti = _db.Utenti();
            string registro = _db.Registro();
            ProvaCommit("Disconnessione prima del COMMIT", "20261202", "B",
                t => InterrompeSessione(t, prima: true), "lotto assente dopo la riconnessione, ripetizione consentita", "0");
            if (_db.Utenti() != utenti || _db.Registro() != registro)
                throw new InvalidDataException("Tabelle alterate dopo l'interruzione prima del COMMIT.");
            Superato("Disconnessione prima del COMMIT", 1);
            Carica("Riprova del lotto assente", "20261202", "B", 3, 2);

            Guid id = ProvaCommit("Risposta persa dopo il COMMIT", "20261203", "C",
                t => InterrompeSessione(t, prima: false), "commit confermato dopo la riconnessione, righe riconciliate=3", "3");
            _db.VerificaCaricamento("20261203", "C", 3, 3);
            if ((Guid)_db.Valore($"SELECT id_esecuzione FROM {RegistroSql} WHERE aggiornamento = '20261203'") != id)
                throw new InvalidDataException("Identificativo nel log diverso da quello persistito.");
            Superato("Risposta persa dopo il COMMIT", 1);
            VerificaInvarianza("Rilancio del lotto confermato", "20261203", Csv("Z", 3), "lotto già acquisito", 0);

            // Per gli altri casi si simula l'errore del client dopo aver predisposto lo stato SQL.
            try
            {
                ProvaCommit("Riconnessione negata", "20261204", "D", t =>
                {
                    t.Commit();
                    _db.Esegue($"ALTER LOGIN [{_db.Utente}] DISABLE");
                }, "esito incerto, verifica non riuscita");
            }
            finally
            {
                _db.Esegue($"ALTER LOGIN [{_db.Utente}] ENABLE");
            }
            _db.VerificaCaricamento("20261204", "D", 3, 4);
            Superato("Riconnessione negata", 1);

            ProvaCommit("Stesso lotto e cardinalità di un altro tentativo", "20261205", "E", t =>
            {
                t.Rollback();
                _db.Esegue($@"INSERT INTO {RegistroSql} (aggiornamento, cardinalita, id_esecuzione)
                    VALUES ('20261205', 3, NEWID())");
            }, "identificativo o cardinalità del lotto non corrispondenti");
            _db.VerificaCaricamento("20261205", "D", 3, 5);
            Superato("Stesso lotto e cardinalità di un altro tentativo", 1);

            ProvaCommit("Snapshot incoerente dopo il COMMIT", "20261206", "F", t =>
            {
                t.Commit();
                _db.Esegue("DELETE TOP (1) FROM tari_utenti_sepi.UTENTI");
            }, "UTENTI e registro incoerenti");
            if ((int)_db.Valore("SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI") != 2)
                throw new InvalidDataException("La verifica ha modificato lo snapshot.");
            Superato("Snapshot incoerente dopo il COMMIT", 1);
        }

        // Il batch mantiene il comando in attesa su uno dei due lati del COMMIT.
        // Si interrompe esclusivamente la sessione ETL identificata nel database temporaneo.
        private void InterrompeSessione(SqlTransaction transazione, bool prima)
        {
            SqlConnection connessione = transazione.Connection;
            using SqlCommand sessione = new("SELECT @@SPID", connessione, transazione);
            int id = Convert.ToInt32(sessione.ExecuteScalar());
            const string attesa = "WAITFOR DELAY '00:00:15';";
            string sql = prima ? attesa + " COMMIT TRANSACTION;" : "COMMIT TRANSACTION; " + attesa;
            using SqlCommand comando = new(sql, connessione, transazione);
            var fine = comando.ExecuteNonQueryAsync();
            var tempo = Stopwatch.StartNew();
            while ((int)_db.Valore($@"SELECT COUNT(*) FROM sys.dm_exec_requests r
                JOIN sys.dm_exec_sessions s ON r.session_id = s.session_id
                WHERE r.session_id = {id} AND s.original_login_name = '{_db.Utente}'
                AND r.database_id = DB_ID() AND r.wait_type = 'WAITFOR'") != 1)
            {
                if (fine.IsCompleted || tempo.ElapsedMilliseconds > 7000)
                    throw new InvalidDataException("Sessione di prova non osservata in WAITFOR.");
                Thread.Sleep(40);
            }
            _db.Esegue($"KILL {id}");
            fine.GetAwaiter().GetResult();
            throw new InvalidDataException("La sessione di prova ha terminato il comando senza errori.");
        }

        // Usa l'entry point applicativo e sostituisce solo l'invio del COMMIT.
        // Nessuna opzione di simulazione è accessibile tramite INI o riga di comando.
        private Guid ProvaCommit(string caso, string lotto, string prefisso, Action<SqlTransaction> invia,
            string messaggio, string caricate = "incerto")
        {
            Console.WriteLine($"[TEST] {_argomenti} - {caso}");
            File.Delete(Log);
            PreparaCsv(lotto, Csv(prefisso, 3));
            TextWriter uscita = Console.Out, errori = Console.Error;
            using StringWriter console = new();
            int codice;
            const string dettaglioRiservato = "DETTAGLIO_DI_PROVA_RISERVATO";
            int tentativi = 0;
            Exception erroreProva = null;
            void Conferma(SqlTransaction t)
            {
                tentativi++;
                try
                {
                    invia(t);
                }
                catch (SqlException) when (t.Connection == null || t.Connection.State != System.Data.ConnectionState.Open)
                {
                    throw;
                }
                catch (Exception errore)
                {
                    erroreProva = errore;
                    throw;
                }
                throw new IOException(dettaglioRiservato);
            }
            try
            {
                Console.SetOut(console);
                Console.SetError(console);
                codice = Applicazione.Esegue(_argomenti.Split(' '),
                    (c, e) => new PubblicatoreSql(c.Accesso, c.RiduzioneMassimaCardinalitaPercentuale, e, Conferma), Ini);
            }
            finally
            {
                Console.SetOut(uscita);
                Console.SetError(errori);
                SqlConnection.ClearAllPools();
            }
            if (erroreProva != null)
                throw erroreProva;
            string log = LeggeLog();
            VerificaRiservatezza(console.ToString());
            if (codice != 1 || tentativi != 1)
                throw new InvalidDataException("Codice, tentativi di commit o riservatezza non conformi.");
            string recupero = caricate switch { "incerto" => "Verificare", "0" => "Riprovare", _ => "NonRipetere" };
            foreach (string testo in new[] { log, console.ToString() })
            {
                VerificaEsito(testo, 1);
                if (testo.Contains(dettaglioRiservato))
                    throw new InvalidDataException("Dettaglio riservato nella diagnostica.");
                if (!testo.Contains("recupero=" + recupero) ||
                    !testo.Contains($"categoria=Commit lette=3 validate=3 caricate={caricate} scartate=0") ||
                    !testo.Contains("errore al commit del lotto " + lotto) || !testo.Contains(messaggio) ||
                    testo.Contains("FINE AGGIORNAMENTO") || testo.Contains("Rollback non riuscito"))
                    throw new InvalidDataException("Diagnostica commit inattesa. Ultimo evento: " + UltimoEvento(log));
            }
            Guid id = VerificaTraccia(log, console.ToString(), codice);
            string evidenza = caricate switch { "incerto" => "Incerta", "0" => "NonPubblicata", _ => "Confermata" };
            if (caso == "Riconnessione negata")
            {
                ControllaTentativo(id, "codice IS NULL AND fine_utc IS NULL");
                string scheda = File.ReadAllText(Appoggio(id));
                VerificaRiservatezza(scheda);
                if (!scheda.Contains(evidenza) || !scheda.Contains(recupero))
                    throw new InvalidDataException("P2.04 - Evidenza locale incerta non conservata.");
            }
            else
                ControllaTentativo(id, $"codice = 1 AND categoria = 'Commit' AND recupero = '{recupero}' AND evidenza = '{evidenza}'");
            return id;
        }
    }
}
