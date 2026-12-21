using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void VerificaTimeout(Stopwatch tempo, string operazione, int limite, bool soloStaging = false)
        {
            long durata = tempo.ElapsedMilliseconds;
            string finale = UltimoEvento(LeggeLog());
            Match scadenza = Regex.Match(finale, $@"timeout operazione={operazione} limite_s={limite} attesa_ms=(\d+)");
            bool copiaIniziata = operazione is "preparazione" or "copia" or "verifica_commit_lettura";
            if (!long.TryParse(scadenza.Groups[1].Value, out long attesa) ||
                !finale.Contains(operazione == "verifica_commit_lettura" ? "recupero=Verificare" : "recupero=Riprovare") ||
                attesa < limite * 1000 - 500 || attesa > durata || durata > (limite + 10) * 1000 ||
                finale.Contains("preparazione_ms=") != (copiaIniziata && !soloStaging) ||
                finale.Contains("copia_ms=") != copiaIniziata)
                throw new InvalidDataException($"Timeout inatteso per {operazione} dopo {durata} ms. " + finale);
            if (operazione is "preparazione" or "copia" &&
                (!finale.Contains("categoria=Caricamento") || !finale.Contains("caricate=0") ||
                 LeggeLog().Contains("FINE AGGIORNAMENTO")))
                throw new InvalidDataException("Esito inatteso dopo il timeout durante il caricamento.");
            Console.WriteLine($"[P1.01] {_argomenti} {scadenza.Value} prova_ms={durata}");
        }

        private void VerificaRilascio()
        {
            BloccaPubblicazione();
            SbloccaPubblicazione();
            if ((int)_db.Valore($@"SELECT COUNT(*) FROM sys.dm_exec_sessions
                WHERE original_login_name IN ('{_db.Utente}', '{_profilo?.Login}')") != 0)
                throw new InvalidDataException("Sessione ETL ancora presente dopo la prova.");
        }

        private void VerificaP101()
        {
            string originale = File.ReadAllText(Ini);
            void Limiti(int preparazione, int copia) => File.WriteAllText(Ini, originale +
                $"\ntimeout_preparazione_secondi={preparazione}\ntimeout_copia_secondi={copia}\n");

            Limiti(0, 120);
            var errore = EsegueProcesso();
            if (errore.Codice != 1 || File.Exists(Log) || !errore.Testo.Contains("categoria=Configurazione") ||
                !errore.Testo.Contains("DATABASE-timeout_preparazione_secondi"))
                throw new InvalidDataException("Timeout nullo accettato o controllo di configurazione tardivo.");
            Superato("Timeout nullo respinto prima del log e della connessione", 1);

            Limiti(1, 3600);
            Carica("Limiti di preparazione minimo e di copia massimo", "20261001", "A", 3, 1);
            Limiti(3600, 1);
            Carica("Limiti di preparazione massimo e di copia minimo", "20261002", "B", 3, 2);

            // Il listener locale lascia pendente la negoziazione iniziale del protocollo SQL.
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int porta = ((IPEndPoint)listener.LocalEndpoint).Port;
                File.WriteAllText(Ini, originale.Replace(DatabaseDiProva.Server, $"tcp:127.0.0.1,{porta}"));
                var tempo = Stopwatch.StartNew();
                VerificaInvarianza("Connessione senza risposta", "20261003", Csv("C", 3),
                    "timeout operazione=connessione", riepilogo: "categoria=Connessione");
                VerificaTimeout(tempo, "connessione", 15);
            }
            finally
            {
                listener.Stop();
            }

            Limiti(2, 4);
            string utenti = _db.Utenti(), registro = _db.Registro();
            _db.Esegue(@"BEGIN TRANSACTION;
                SELECT COUNT_BIG(*) FROM tari_utenti_sepi.UTENTI WITH (TABLOCK, HOLDLOCK);");
            try
            {
                var tempo = Stopwatch.StartNew();
                Avvia("Preparazione bloccata", "20261003", Csv("C", 3), 1, "timeout operazione=preparazione");
                VerificaTimeout(tempo, "preparazione", 2);
            }
            finally
            {
                _db.Esegue("ROLLBACK TRANSACTION");
            }
            VerificaRilascio();
            if (_db.Utenti() != utenti || _db.Registro() != registro)
                throw new InvalidDataException("Dati alterati dopo il timeout di preparazione.");
            Superato("Preparazione bloccata, dati invariati dopo il rilascio del blocco", 1);
            Carica("Rilancio dopo timeout di preparazione", "20261003", "C", 3, 3);
            VerificaInvarianza("Duplicato dopo timeout di preparazione", "20261003", Csv("C", 3),
                "lotto già acquisito", 0);

            Guid id;
            try
            {
                var tempo = Stopwatch.StartNew();
                id = ProvaCommit("Verifica del commit bloccata", "20261004", "D", t =>
                {
                    t.Commit();
                    _db.Esegue(@"BEGIN TRANSACTION;
                        SELECT COUNT_BIG(*) FROM tari_utenti_sepi.UTENTI WITH (TABLOCKX, HOLDLOCK);");
                }, "esito incerto, verifica non riuscita");
                VerificaTimeout(tempo, "verifica_commit_lettura", 15);
            }
            finally
            {
                _db.Esegue("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION");
            }
            VerificaRilascio();
            _db.VerificaCaricamento("20261004", "D", 3, 4);
            if ((Guid)_db.Valore($"SELECT id_esecuzione FROM {RegistroSql} WHERE aggiornamento = '20261004'") != id)
                throw new InvalidDataException("Esecuzione diversa dopo la verifica del commit.");
            Superato("Esito incerto dopo un solo COMMIT e timeout della verifica", 1);

            // L'ultima riga deve davvero appartenere al secondo batch.
            _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.ritardo ON tari_utenti_sepi.UTENTI AFTER INSERT AS
                IF EXISTS (SELECT 1 FROM inserted WHERE codice_soggetto = 'E0010001')
                BEGIN
                    IF (SELECT COUNT(*) FROM inserted) <> 1 THROW 51007, 'Batch inatteso', 1;
                    WAITFOR DELAY '00:00:25';
                END");
            try
            {
                var tempo = Stopwatch.StartNew();
                VerificaInvarianza("Timeout nel secondo batch", "20261005", Csv("E", 10001),
                    "timeout operazione=copia", riepilogo: "categoria=Caricamento");
                VerificaTimeout(tempo, "copia", 4);
            }
            finally
            {
                _db.Esegue("DROP TRIGGER tari_utenti_sepi.ritardo");
            }
            VerificaRilascio();
            Carica("Rilancio dopo rollback di entrambi i batch", "20261005", "E", 10001, 5);
            VerificaInvarianza("Duplicato dopo timeout di copia", "20261005", Csv("E", 10001),
                "lotto già acquisito", 0);
        }

        private void MisuraCaricamento()
        {
            int lotti = 0;
            foreach (int righe in new[] { 66820, 100000 })
            {
                // Il secondo lancio sostituisce uno snapshot della stessa dimensione.
                lotti++;
                Carica($"Prepara snapshot da {righe} righe", "2026110" + lotti, "M", righe, lotti, perMisura: true);
                lotti++;
                _piccoMemoria = 0;
                _piccoTempDb = 0;
                Carica($"Misura sostituzione di {righe} righe", "2026110" + lotti, "N", righe, lotti, perMisura: true);
                string finale = UltimoEvento(LeggeLog());
                var tempi = Regex.Match(finale, @"preparazione_ms=\d+ copia_ms=\d+");
                var totale = Regex.Match(finale, @"durata_ms=\d+");
                if (!tempi.Success || !totale.Success)
                    throw new InvalidDataException("Misure del caricamento mancanti.");
                long byteCsv = new FileInfo(Directory.GetFiles(_cartella, "*.csv")[0]).Length;
                if (byteCsv / righe != 220)
                    throw new InvalidDataException("Dimensione media delle righe di prova inattesa.");
                Console.WriteLine($"[P1.01] {_argomenti} righe={righe} {tempi.Value} {totale.Value} byte={byteCsv} picco_bytes={_piccoMemoria} tempdb_bytes={_piccoTempDb}");
                _piccoMemoria = null;
            }
        }
    }
}
