using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        // Solo nel database effimero. Il blocco del collaudo è distinto da quello
        // di pubblicazione e ferma il primo processo dentro il secondo batch.
        private const string RisorsaCopia = @"
            DECLARE @risorsa nvarchar(255) = N'P1.04:Copia', @esito int;";

        private void VerificaP104(bool stessoLotto, bool timeout)
        {
            string caso = "P1.04 - " + (stessoLotto ? "Stesso lotto" : "Lotti diversi") +
                (timeout ? " con timeout" : " entro il limite");
            const string primo = "20260802";
            string secondo = stessoLotto ? primo : "20260803";
            string prefisso = stessoLotto ? "B" : "C";
            Carica(caso + " - Snapshot iniziale", "20260801", "A", 3, 1);
            string utenti = _db.Utenti(), registro = _db.Registro();
            const string iniziale = "SELECT id_esecuzione FROM " + RegistroSql + " WHERE aggiornamento = '20260801'";
            Guid idIniziale = (Guid)_db.Valore(iniziale);

            Console.WriteLine($"[TEST] {_argomenti} - {caso}");
            File.Delete(Log);
            PreparaCsv(primo, Csv("B", 10001));
            _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.attesa_copia ON tari_utenti_sepi.UTENTI
                AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted WHERE codice_soggetto = 'B0010001') RETURN;
                    IF (SELECT COUNT(*) FROM inserted) <> 1 OR
                       (SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI) <> 10001
                        THROW 51008, 'Batch inatteso', 1;" + RisorsaCopia + @"
                    EXEC @esito = sys.sp_getapplock @Resource = @risorsa, @DbPrincipal = 'public',
                        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
                    IF @esito < 0 THROW 51009, 'Attesa del collaudo scaduta', 1;
                END");
            try
            {
                VerificaInterruzione(caso, secondo, prefisso, timeout);
            }
            finally
            {
                _db.Esegue("DROP TRIGGER tari_utenti_sepi.attesa_copia");
            }

            if (timeout)
            {
                if (_db.Utenti() != utenti || _db.Registro() != registro)
                    throw new InvalidDataException("Snapshot o registro alterati prima del rilancio.");
                Superato(caso + " - Interruzione dopo la scadenza, dati invariati", 1, 1);
                Carica(caso + " - Rilancio controllato", secondo, prefisso, 10001, 2);
            }
            else
            {
                _db.VerificaCaricamento(secondo, prefisso, 10001, 2);
                Superato(caso + " - Pubblica il processo in attesa", 1, 0);
            }

            if (!idIniziale.Equals(_db.Valore(iniziale)))
                throw new InvalidDataException("Registrazione del lotto iniziale persa o sostituita.");
            VerificaInvarianza(caso + " - Duplicato senza scritture", secondo, Csv(prefisso, 10001),
                "lotto già acquisito", 0, "lette=0 validate=0 caricate=0 scartate=0");
            if (!stessoLotto)
                VerificaInvarianza(caso + " - Primo lotto ormai superato", primo, Csv("B", 10001),
                    "superato da un aggiornamento più recente", riepilogo: "recupero=NonRipetere");
            VerificaRilascio();
        }

        private void VerificaInterruzione(string caso, string lotto, string prefisso, bool timeout)
        {
            Task<(int Codice, string Testo)> primo = null, secondo = null;
            BloccaRisorsa(RisorsaCopia);
            try
            {
                // Il secondo ETL deve raggiungere sp_getapplock prima che la preparazione
                // della tabella possa bloccarne l'accesso ai metadati.
                _db.Esegue(@"BEGIN TRANSACTION;
                    SELECT COUNT_BIG(*) FROM tari_utenti_sepi.UTENTI WITH (TABLOCK, HOLDLOCK);");
                int titolare, inCoda;
                var tempo = new Stopwatch();
                try
                {
                    primo = Task.Run(EsegueProcesso);
                    titolare = AttendeSessioneBloccata(preparazione: true);
                    // Il primo ha già chiuso il file e detiene il blocco di pubblicazione.
                    if (prefisso != "B")
                        PreparaCsv(lotto, Csv(prefisso, 10001));
                    tempo.Start();
                    secondo = Task.Run(EsegueProcesso);
                    inCoda = AttendeSessioneBloccata(titolare);
                }
                finally
                {
                    _db.Esegue("ROLLBACK TRANSACTION");
                }

                // Confermare la stessa coppia durante il secondo batch, prima del guasto.
                if (AttendeSessioneBloccata() != titolare || AttendeSessioneBloccata(titolare) != inCoda)
                    throw new InvalidDataException("Sessioni concorrenti cambiate durante la copia.");
                if (timeout)
                {
                    secondo.GetAwaiter().GetResult();
                    VerificaTimeout(tempo, "blocco", 10);
                    if (AttendeSessioneBloccata() != titolare)
                        throw new InvalidDataException("Sessione di copia cambiata dopo il timeout.");
                }
                _db.Esegue($"KILL {titolare}");
            }
            finally
            {
                try { SbloccaRisorsa(RisorsaCopia); }
                finally
                {
                    try { primo?.GetAwaiter().GetResult(); }
                    finally { secondo?.GetAwaiter().GetResult(); }
                }
            }

            VerificaRilascio();
            var a = primo.Result;
            var b = secondo.Result;
            var (logA, logB) = TracceConcorrenti(LeggeLog(), a, b);
            string finale = UltimoEvento(logA);
            if (a.Codice != 1 || !finale.Contains("origine=Caricamento") ||
                !finale.Contains("inserimento dati fallito") || !finale.Contains("secondario=Rollback") ||
                !finale.Contains("categoria=Rollback lette=10001 validate=10001 caricate=incerto scartate=0") ||
                !finale.Contains("recupero=Verificare") || logA.Contains("FINE AGGIORNAMENTO"))
                throw new InvalidDataException(caso + " - Esito inatteso del primo processo. " + finale);

            if (timeout)
            {
                if (b.Codice != 1 || !UltimoEvento(logB).Contains(
                    "categoria=Concorrenza lette=10001 validate=10001 caricate=0 scartate=0") ||
                    logB.Contains("FINE AGGIORNAMENTO"))
                    throw new InvalidDataException(caso + " - Atteso timeout del secondo processo. " + UltimoEvento(logB));
            }
            else
            {
                if (b.Codice != 0 || !logB.Contains($"FINE AGGIORNAMENTO - {lotto} - righe riconciliate=10001"))
                    throw new InvalidDataException(caso + " - Pubblicazione non riuscita. " + UltimoEvento(logB));
                VerificaPubblicazione(logB, lotto, 10001);
            }
        }

        // Il primo ETL attende la sessione amministrativa, il secondo attende il primo.
        // Il tempo trascorso da solo non dimostra che ci sia stata contesa.
        private int AttendeSessioneBloccata(int? bloccante = null, bool preparazione = false)
        {
            // In preparazione il primo ha già il blocco applicativo. Durante la
            // copia attende quello del trigger. Il secondo resta in coda sul primo.
            string stato = preparazione ? "GRANT" : "WAIT";
            var tempo = Stopwatch.StartNew();
            while (tempo.ElapsedMilliseconds < 7000)
            {
                object id = _db.Valore($@"SELECT MIN(r.session_id) FROM sys.dm_exec_requests r
                    JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id
                    WHERE r.database_id = DB_ID() AND s.original_login_name = '{_db.Utente}'
                    AND r.blocking_session_id = {bloccante?.ToString() ?? "@@SPID"}
                    AND EXISTS (SELECT 1 FROM sys.dm_tran_locks l
                        WHERE l.request_session_id = r.session_id AND l.resource_database_id = DB_ID()
                        AND l.resource_type = 'APPLICATION' AND l.request_status = '{stato}'
                        AND l.request_owner_type = 'TRANSACTION' AND l.request_mode = 'X')
                    HAVING COUNT(*) = 1");
                if (id != null && id != DBNull.Value)
                    return Convert.ToInt32(id);
                Thread.Sleep(40);
            }
            string fase = preparazione ? "preparazione del primo processo"
                : bloccante.HasValue ? "attesa del secondo processo" : "secondo batch del primo processo";
            object attese = _db.Valore($@"SELECT STRING_AGG(ISNULL(r.wait_type, N'attivo'), N', ')
                FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id
                WHERE r.database_id = DB_ID() AND s.original_login_name = '{_db.Utente}'");
            throw new InvalidDataException($"Attesa non osservata per {fase}. Attese SQL rilevate: {attese}.");
        }
    }
}
