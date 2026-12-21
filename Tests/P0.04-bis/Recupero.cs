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
        private void VerificaP102()
        {
            Carica("P1.02 - Snapshot iniziale", "20261101", "A", 3, 1);
            VerificaRollbackInterrotto();
            VerificaLogDopoCommit();
            VerificaInvarianza("P1.02 - Duplicato dopo il ripristino del log", "20261102",
                Csv("Z", 3), "lotto già acquisito", 0);
            VerificaDisconnessioneDuranteVerifica();
        }

        // Nell'istanza effimera ogni database ha un login ETL dedicato. Interrompere solo
        // la sua singola richiesta, dopo aver osservato l'attesa prevista nel database di prova.
        private void InterrompeAttesa(bool verificaCommit)
        {
            string condizione = verificaCommit
                ? @"EXISTS (SELECT 1 FROM sys.dm_tran_locks l
                    WHERE l.request_session_id = r.session_id AND l.resource_database_id = DB_ID()
                    AND l.resource_type = 'APPLICATION' AND l.request_status = 'WAIT')"
                : "r.wait_type = 'WAITFOR'";
            var tempo = Stopwatch.StartNew();
            while (tempo.ElapsedMilliseconds < 7000)
            {
                object sessione = _db.Valore($@"SELECT MIN(r.session_id) FROM sys.dm_exec_requests r
                    JOIN sys.dm_exec_sessions s ON r.session_id = s.session_id
                    WHERE r.database_id = DB_ID() AND s.original_login_name = '{_db.Utente}'
                    AND {condizione} HAVING COUNT(*) = 1");
                if (sessione != null && sessione != DBNull.Value)
                {
                    _db.Esegue($"KILL {Convert.ToInt32(sessione)}");
                    return;
                }
                Thread.Sleep(40);
            }
            throw new InvalidDataException("Sessione ETL di prova non osservata in attesa.");
        }

        private void VerificaRollbackInterrotto()
        {
            string utenti = _db.Utenti(), registro = _db.Registro();
            File.Delete(Log);
            PreparaCsv("20261102", Csv("B", 3));
            _db.Esegue($@"CREATE TRIGGER tari_utenti_sepi.attesa_registro ON {RegistroSql}
                AFTER INSERT AS WAITFOR DELAY '00:00:15';");
            var processo = Task.Run(EsegueProcesso);
            try
            {
                InterrompeAttesa(verificaCommit: false);
            }
            finally
            {
                try { processo.GetAwaiter().GetResult(); }
                finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.attesa_registro"); }
            }

            var esito = processo.Result;
            string log = LeggeLog();
            VerificaTraccia(log, esito.Testo, 1);
            string finale = UltimoEvento(log);
            if (esito.Codice != 1 || !esito.Testo.Contains(finale) ||
                !finale.Contains("origine=Registro") || !finale.Contains("aggiornamento registro fallito (errore SQL ") ||
                !finale.Contains("secondario=Rollback") || !finale.Contains("recupero=Verificare") ||
                !finale.Contains("categoria=Rollback lette=3 validate=3 caricate=incerto scartate=0") ||
                _db.Utenti() != utenti || _db.Registro() != registro)
                throw new InvalidDataException("Errore di registro o rollback non riconosciuto. " + finale);
            VerificaRilascio();
            Superato("P1.02 - Errore SQL al registro e rollback non confermato", 1);
        }

        private void VerificaLogDopoCommit()
        {
            File.Delete(Log);
            PreparaCsv("20261102", Csv("B", 3));
            BloccaPubblicazione();
            var processo = Task.Run(EsegueProcesso);
            try
            {
                AttendeProcessi(1);
                // La prossima scrittura sul log avviene solo dopo la risposta del COMMIT.
                File.Move(Log, Log + ".inizio");
                Directory.CreateDirectory(Log);
            }
            finally
            {
                SbloccaPubblicazione();
                try { processo.GetAwaiter().GetResult(); }
                finally { if (Directory.Exists(Log)) Directory.Delete(Log); }
            }

            var esito = processo.Result;
            string finale = UltimoEvento(esito.Testo);
            if (esito.Codice != 1 || !finale.Contains("commit già confermato per il lotto 20261102") ||
                !finale.Contains("categoria=Log") || !finale.Contains("recupero=NonRipetere") ||
                IdEsecuzione(File.ReadAllText(Log + ".inizio")) != IdEsecuzione(esito.Testo))
                throw new InvalidDataException("Indicazione di recupero mancante dopo il commit.");
            ControllaTentativo(IdEsecuzione(esito.Testo), "codice = 1 AND categoria = 'Log' AND caricate = 3 " +
                "AND evidenza = 'Confermata' AND recupero = 'NonRipetere'");
            VerificaPubblicazione(esito.Testo, "20261102", 3);
            _db.VerificaCaricamento("20261102", "B", 3, 2);
            Superato("P1.02 - Log indisponibile dopo commit confermato", 1);
        }

        private void VerificaDisconnessioneDuranteVerifica()
        {
            Task interruzione = null;
            Guid id;
            try
            {
                id = ProvaCommit("P1.02 - Interruzione della verifica", "20261103", "C", t =>
                {
                    t.Commit();
                    BloccaPubblicazione();
                    interruzione = Task.Run(() => InterrompeAttesa(verificaCommit: true));
                }, "secondario=VerificaCommit");
            }
            finally
            {
                if (interruzione != null)
                {
                    try { interruzione.GetAwaiter().GetResult(); }
                    finally { SbloccaPubblicazione(); }
                }
            }

            string finale = UltimoEvento(LeggeLog());
            if (!finale.Contains("esito incerto, verifica non riuscita") || !finale.Contains("IOException") ||
                (Guid)_db.Valore($"SELECT id_esecuzione FROM {RegistroSql} WHERE aggiornamento = '20261103'") != id)
                throw new InvalidDataException("Verifica interrotta o identificativo non riconosciuto.");
            _db.VerificaCaricamento("20261103", "C", 3, 3);
            VerificaRilascio();
            Superato("P1.02 - Disconnessione durante la verifica del commit", 1);
        }
    }
}
