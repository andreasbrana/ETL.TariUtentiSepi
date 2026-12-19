using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void VerificaP005()
        {
            VerificaInvarianza("Duplicato storico", "20261201", Csv("D", 3), "lotto già acquisito", 0);
            VerificaInvarianza("Lotto precedente mai pubblicato", "20261130", Csv("D", 3),
                "superato da un aggiornamento più recente");

            BloccaPubblicazione();
            try
            {
                var tempo = Stopwatch.StartNew();
                VerificaInvarianza("Timeout del blocco esclusivo", "20261204", Csv("D", 3),
                    "timeout operazione=blocco", riepilogo: "categoria=Concorrenza");
                VerificaTimeout(tempo, "blocco", 10);
            }
            finally
            {
                SbloccaPubblicazione();
            }
            VerificaRilascio();

            // La riconciliazione deve funzionare anche con la soglia opzionale disattivata.
            string originale = File.ReadAllText(Ini);
            File.WriteAllText(Ini, originale.Replace("riduzione_massima_cardinalita_percentuale=25", ""));
            try
            {
                ProvaTrigger("Riga residua prima della registrazione", @"ON tari_utenti_sepi.UTENTI AFTER DELETE AS
                    INSERT INTO tari_utenti_sepi.UTENTI (codice_soggetto, data_inizio_occupazione)
                    VALUES (N'EXTRA', DATEFROMPARTS(2026, 1, 1))",
                    "attese=3, presenti=4");
                ProvaTrigger("Inserimento ignorato dal registro", @"ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI
                    INSTEAD OF INSERT AS BEGIN SET NOCOUNT ON; RETURN; END",
                    "riconciliazione registro fallita");
                ProvaTrigger("Cardinalità del registro alterata", @"ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI
                    AFTER INSERT AS UPDATE r SET cardinalita = 99 FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI r
                    JOIN inserted i ON r.aggiornamento = i.aggiornamento",
                    "riconciliazione registro fallita");
                ProvaTrigger("Riga persa durante la registrazione", @"ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI
                    AFTER INSERT AS DELETE TOP (1) FROM tari_utenti_sepi.UTENTI",
                    "attese=3, presenti=2");
            }
            finally
            {
                File.WriteAllText(Ini, originale);
            }

            Carica("Riprova dopo errori di riconciliazione", "20261204", "D", 3, 4);
            VerificaProcessiConcorrenti(stessoLotto: true);
            VerificaProcessiConcorrenti(stessoLotto: false);
        }

        private void ProvaTrigger(string caso, string definizione, string messaggio)
        {
            _db.Esegue("CREATE TRIGGER tari_utenti_sepi.anomalia " + definizione);
            try
            {
                VerificaInvarianza(caso, "20261204", Csv("D", 3), messaggio);
            }
            finally
            {
                _db.Esegue("DROP TRIGGER tari_utenti_sepi.anomalia");
            }
        }

        // Una terza sessione trattiene il lock finché entrambi gli ETL hanno superato
        // il controllo preliminare e sono visibilmente in attesa dentro SQL Server.
        private const string Risorsa = @"
            DECLARE @risorsa nvarchar(255) = CONCAT(N'ETL.TariUtentiSepi:UTENTI:',
                OBJECT_ID(N'tari_utenti_sepi.UTENTI', N'U'));
            DECLARE @esito int;";

        private void BloccaPubblicazione() => BloccaRisorsa(Risorsa);

        private void BloccaRisorsa(string dichiarazione)
        {
            if ((int)_db.Valore(dichiarazione + @"
                EXEC @esito = sys.sp_getapplock @Resource = @risorsa, @DbPrincipal = 'public',
                    @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;
                SELECT @esito;") != 0)
                throw new InvalidOperationException("Blocco di prova non acquisito.");
        }

        private void SbloccaPubblicazione() => SbloccaRisorsa(Risorsa);

        private void SbloccaRisorsa(string dichiarazione)
        {
            if ((int)_db.Valore(dichiarazione + @"
                EXEC @esito = sys.sp_releaseapplock @Resource = @risorsa,
                    @DbPrincipal = 'public', @LockOwner = 'Session';
                SELECT @esito;") != 0)
                throw new InvalidOperationException("Blocco di prova non rilasciato.");
        }

        private void AttendeProcessi(int numero)
        {
            var tempo = Stopwatch.StartNew();
            while (tempo.ElapsedMilliseconds < 7000)
            {
                if ((int)_db.Valore(@"SELECT COUNT(DISTINCT request_session_id)
                    FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID()
                    AND resource_type = 'APPLICATION' AND request_status = 'WAIT'
                    AND request_owner_type = 'TRANSACTION' AND request_mode = 'X'") == numero)
                    return;
                Thread.Sleep(40);
            }
            throw new InvalidDataException($"Attesi {numero} processi in coda sul blocco SQL.");
        }

        private static (string A, string B) TracceConcorrenti(string log,
            (int Codice, string Testo) a, (int Codice, string Testo) b)
        {
            if (Regex.Matches(log, "AVVIO PROCEDURA").Count != 2 ||
                Regex.Matches(log, "CONCLUSIONE PROCEDURA|FALLIMENTO PROCEDURA").Count != 2)
                throw new InvalidDataException("Log condiviso incompleto.");

            Guid idA = IdEsecuzione(a.Testo), idB = IdEsecuzione(b.Testo);
            if (idA == idB)
                throw new InvalidDataException("Le due esecuzioni concorrenti hanno lo stesso identificativo.");
            string logA = EventiDi(log, idA), logB = EventiDi(log, idB);
            VerificaTraccia(logA, a.Testo, a.Codice);
            VerificaTraccia(logB, b.Testo, b.Codice);
            return (logA, logB);
        }

        private void VerificaProcessiConcorrenti(bool stessoLotto)
        {
            string caso = stessoLotto ? "Due processi sullo stesso lotto" : "Due processi su date diverse";
            Console.WriteLine($"[TEST] {_argomenti} - {caso}");
            File.Delete(Log);
            // Il lotto del 07 supera il limite di 10.000 righe di un singolo batch.
            if (stessoLotto)
                PreparaCsv("20261205", Csv("E", 4));
            else
                PreparaCsv("20261207", Csv("G", 10001));
            Task<(int Codice, string Testo)> primo = null, secondo = null;
            BloccaPubblicazione();
            try
            {
                primo = Task.Run(EsegueProcesso);
                AttendeProcessi(1);
                // Il primo processo ha già chiuso il file e validato il suo snapshot.
                if (!stessoLotto)
                    PreparaCsv("20261206", Csv("F", 5));
                secondo = Task.Run(EsegueProcesso);
                AttendeProcessi(2);
            }
            finally
            {
                SbloccaPubblicazione();
                primo?.GetAwaiter().GetResult();
                secondo?.GetAwaiter().GetResult();
            }

            var a = primo.Result;
            var b = secondo.Result;
            string log = LeggeLog();
            var (logA, logB) = TracceConcorrenti(log, a, b);
            if (log.Contains("Rollback non riuscito"))
                throw new InvalidDataException("Rollback fallito.");
            if (stessoLotto)
            {
                if (a.Codice != 0 || b.Codice != 0 || !log.Contains("lotto già acquisito, nessuna modifica") ||
                    Regex.Matches(log, "FINE AGGIORNAMENTO").Count != 1 ||
                    a.Testo.Contains("nessuna modifica") == b.Testo.Contains("nessuna modifica"))
                    throw new InvalidDataException("Attesi un caricamento e un duplicato senza scritture.");
                _db.VerificaCaricamento("20261205", "E", 4, 5);
                bool primoImportato = a.Testo.Contains("aggiornamento importato");
                VerificaPubblicazione(primoImportato ? logA : logB, "20261205", 4);
                if (!(primoImportato ? logB : logA).Contains("lette=4 validate=4 caricate=0 scartate=0"))
                    throw new InvalidDataException("Il secondo processo ha attribuito a sé il caricamento.");
            }
            else
            {
                // SQL Server non garantisce l'ordine di concessione. Se il 06 entra
                // per primo, sono leciti due commit. In entrambi i casi deve restare il 07.
                bool precedenteImportato = b.Codice == 0 && b.Testo.Contains("aggiornamento importato - 20261206");
                bool precedenteSuperato = b.Codice == 1 && b.Testo.Contains("lotto 20261206 superato");
                if (a.Codice != 0 || !a.Testo.Contains("aggiornamento importato - 20261207") ||
                    !log.Contains("FINE AGGIORNAMENTO - 20261207 - righe riconciliate=10001") ||
                    !(precedenteImportato || precedenteSuperato))
                    throw new InvalidDataException("Esito errato per i lotti concorrenti.");
                _db.VerificaCaricamento("20261207", "G", 10001, precedenteImportato ? 7 : 6);
                VerificaPubblicazione(logA, "20261207", 10001);
                if (precedenteImportato)
                    VerificaPubblicazione(logB, "20261206", 5);
                else if (!logB.Contains("categoria=Concorrenza lette=5 validate=5 caricate=0 scartate=0"))
                    throw new InvalidDataException("Conteggi errati per il lotto superato.");
            }
            Superato(caso, a.Codice, b.Codice);
        }
    }
}
