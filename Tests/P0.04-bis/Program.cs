using System;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private readonly DatabaseDiProva _db;
        private readonly string _argomenti;
        private readonly string _cartella = Path.Combine(Path.GetTempPath(), "SEPi-" + Guid.NewGuid().ToString("N"));
        private string Eseguibile => Path.Combine(_cartella, "ETL.TariUtentiSepi.exe");
        private string Ini => Path.ChangeExtension(Eseguibile, ".ini");
        private string Log => Path.Combine(_cartella, "esito.log");
        private static int _superati;
        private long? _piccoMemoria;
        private long _piccoTempDb;

        private Program(DatabaseDiProva db, string argomenti)
        {
            _db = db;
            _argomenti = argomenti;
        }

        private static int Main()
        {
            if (Environment.GetEnvironmentVariable("TIPO_RUNNER") != "github-hosted" ||
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            {
                Console.Error.WriteLine("Collaudo riservato alla VM temporanea di GitHub Actions.");
                return 1;
            }

            try
            {
                foreach (string argomenti in new[] { "-a", "-a -p" })
                {
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP204()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP105()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP202()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP203()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve());
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP005Bis()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP008()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP009()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP009Bis()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP101()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP102()));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.VerificaP103()));
                    foreach (bool stessoLotto in new[] { true, false })
                        foreach (bool timeout in new[] { false, true })
                            DatabaseDiProva.Collauda(db => new Program(db, argomenti)
                                .EsegueProve(p => p.VerificaP104(stessoLotto, timeout)));
                    DatabaseDiProva.Collauda(db => new Program(db, argomenti).EsegueProve(p => p.MisuraCaricamento()));
                }

                Console.WriteLine($"Integrazione ETL e sicurezza - {_superati} prove superate.");
                return 0;
            }
            catch (Exception errore)
            {
                // Non esportare INI, password, SQL generato o dati del CSV nella diagnostica.
                string dettaglio = errore switch
                {
                    System.ComponentModel.Win32Exception win => $"Errore Windows {win.NativeErrorCode}",
                    SqlException sql => $"SQL {sql.Number} alla riga {sql.LineNumber}",
                    InvalidDataException => errore.Message,
                    InvalidOperationException => errore.Message,
                    _ => errore.GetType().Name
                };
                Console.Error.WriteLine($"[FAIL] {_superati} prove superate prima dell'errore - {dettaglio}");
                return 1;
            }
        }

        private void EsegueProve(Action<Program> gruppo = null)
        {
            Directory.CreateDirectory(_cartella);
            try
            {
                string origine = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Path.GetFileName(Eseguibile));
                File.Copy(origine, Eseguibile);
                File.Copy(origine + ".config", Eseguibile + ".config");
                byte[] password = Encoding.Unicode.GetBytes(_db.Password);
                try
                {
                    File.WriteAllBytes(Path.Combine(_cartella, "test.dpapi"),
                        ProtectedData.Protect(password, null, DataProtectionScope.CurrentUser));
                }
                finally
                {
                    Array.Clear(password, 0, password.Length);
                }
                File.WriteAllText(Ini, $@"[LOG]
file={Log}
[AGGIORNAMENTI]
percorso={_cartella}
prefisso=test_
suffisso=_sepi
estensione=.csv
separatore_csv=;
codifica_csv=windows-1252
separatore_terminale_csv=true
riduzione_massima_cardinalita_percentuale=25
[DATABASE]
server={DatabaseDiProva.Server}
nome={_db.Nome}
schema=tari_utenti_sepi
autenticazione=sql
utente={_db.Utente}
file_password=test.dpapi");

                if (gruppo != null)
                {
                    gruppo(this);
                    return;
                }

                VerificaVincoliUtenti();
                Carica("Prima acquisizione", "20261201", "A", 4, 1);
                VerificaP007();
                VerificaP006();
                Carica("Sostituzione alla soglia del 25%", "20261202", "B", 3, 2);

                // Anche un file diverso con la stessa data deve essere ignorato.
                VerificaInvarianza("Lotto già registrato", "20261202", Csv("C", 4), "lotto già acquisito", 0);
                VerificaInvarianza("File assente", null, null, "nessun aggiornamento disponibile");
                VerificaInvarianza("CSV vuoto", "20261203", "", "file CSV vuoto");
                VerificaInvarianza("Sola intestazione", "20261203", Intestazione, "non contiene record");
                VerificaInvarianza("Record errato dopo uno valido", "20261203", Csv("C", 1) + "errato;\n", "riga CSV 3");
                VerificaInvarianza("Riduzione oltre soglia", "20261203", Csv("C", 2), "riduzione di cardinalità");

                string valido = Csv("C", 3);
                _db.Esegue($"DENY EXECUTE ON tari_utenti_sepi.GiaAcquisito TO [{_db.Utente}]");
                VerificaInvarianza("Lettura registro negata", "20261203", valido, "errore SQL 229",
                    riepilogo: "categoria=Autorizzazione lette=0 validate=0 caricate=0 scartate=0");
                _db.Esegue($"REVOKE EXECUTE ON tari_utenti_sepi.GiaAcquisito FROM [{_db.Utente}]");

                _db.Esegue($"DENY EXECUTE ON tari_utenti_sepi.InserisciUtenze TO [{_db.Utente}]");
                try
                {
                    VerificaInvarianza("P2.02 - Diniego della procedura di copia dopo la preparazione", "20261203",
                        valido, "inserimento dati fallito (errore SQL 229)",
                        riepilogo: "categoria=Autorizzazione lette=3 validate=3 caricate=0 scartate=0");
                }
                finally
                {
                    _db.Esegue($"REVOKE EXECUTE ON tari_utenti_sepi.InserisciUtenze FROM [{_db.Utente}]");
                }

                // L'indice forza un errore durante l'inserimento.
                _db.Esegue("CREATE UNIQUE INDEX ux_prova ON tari_utenti_sepi.UTENTI(codice_soggetto)");
                VerificaInvarianza("Rollback durante la copia", "20261203",
                    valido.Replace("C0000003", "C0000001"), "inserimento dati fallito",
                    riepilogo: "categoria=Caricamento lette=3 validate=3 caricate=0 scartate=0");
                _db.Esegue("DROP INDEX ux_prova ON tari_utenti_sepi.UTENTI");

                _db.Esegue($"DENY EXECUTE ON tari_utenti_sepi.RegistraLotto TO [{_db.Utente}]");
                VerificaInvarianza("Rollback dopo la copia", "20261203", valido, "aggiornamento registro fallito",
                    riepilogo: "categoria=Autorizzazione lette=3 validate=3 caricate=0 scartate=0");
                _db.Esegue($"REVOKE EXECUTE ON tari_utenti_sepi.RegistraLotto FROM [{_db.Utente}]");

                Carica("Riprova dello stesso lotto dopo rollback", "20261203", "C", 3, 3);

                VerificaP005();
            }
            finally
            {
                Directory.Delete(_cartella, recursive: true);
            }
        }

        private void Carica(string caso, string lotto, string prefisso, int quanti, int lotti, bool perMisura = false)
        {
            string log = Avvia(caso, lotto, Csv(prefisso, quanti, perMisura), 0, "aggiornamento importato - " + lotto);
            if (!log.Contains($"FINE AGGIORNAMENTO - {lotto} - righe riconciliate={quanti}"))
                throw new InvalidDataException("Cardinalità riconciliata assente dal log.");
            _db.VerificaCaricamento(lotto, prefisso, quanti, lotti);
            VerificaPubblicazione(log, lotto, quanti);
            Superato(caso, 0);
        }

        private void VerificaInvarianza(string caso, string lotto, string input, string messaggio, int atteso = 1,
            string riepilogo = null, bool correggere = false)
        {
            string utenti = _db.Utenti();
            string registro = _db.Registro();
            string log = Avvia(caso, lotto, input, atteso, messaggio);
            if (!UltimoEvento(log).Contains(riepilogo ?? "caricate=0"))
                throw new InvalidDataException("Riepilogo inatteso per un lotto non pubblicato.");
            if (correggere && !UltimoEvento(log).Contains("recupero=Correggere"))
                throw new InvalidDataException("Indicazione di recupero inattesa.");
            if (log.Contains("FINE AGGIORNAMENTO") || log.Contains("Rollback non riuscito"))
                throw new InvalidDataException("Esito transazione inatteso.");
            if (_db.Utenti() != utenti || _db.Registro() != registro)
                throw new InvalidDataException("Contenuto di UTENTI o UTENTI_AGGIORNAMENTI modificato.");
            Superato(caso, atteso);
        }

        private string Avvia(string caso, string lotto, string input, int atteso, string messaggio)
        {
            Console.WriteLine($"[TEST] {_argomenti} - {caso}");
            File.Delete(Log);
            PreparaCsv(lotto, input);
            return VerificaProcesso(atteso, messaggio);
        }

        private string VerificaProcesso(int atteso, string messaggio)
        {
            var risultato = EsegueProcesso();
            string log = LeggeLog();
            if (risultato.Codice != atteso || !log.Contains(messaggio) ||
                !log.Contains(_argomenti == "-a" ? "| |" : "|P|"))
                throw new InvalidDataException($"Exit code {risultato.Codice} (atteso {atteso}), log inatteso. " +
                    "Ultimo evento: " + UltimoEvento(log));
            VerificaTraccia(log, risultato.Testo, atteso);
            return log;
        }

        private string LeggeLog()
        {
            string log = File.Exists(Log) ? File.ReadAllText(Log) : "";
            VerificaRiservatezza(log);
            return log;
        }

        private void PreparaCsv(string lotto, string input)
        {
            foreach (string file in Directory.GetFiles(_cartella, "*.csv"))
                File.Delete(file);
            foreach (string file in Directory.GetFiles(_cartella, "*.csv.manifest"))
                File.Delete(file);
            if (input != null)
                Consegna(Path.Combine(_cartella, $"test_{lotto}_sepi.csv"), lotto, input);
        }

        private (int Codice, string Testo) EsegueProcesso()
        {
            var avvio = new ProcessStartInfo(Eseguibile, _argomenti)
            {
                UseShellExecute = false,
                WorkingDirectory = _cartella,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                RedirectStandardError = true
            };
            if (_profilo != null)
                _profilo.PreparaAvvio(avvio, Log);
            using var processo = Process.Start(avvio);
            var uscita = processo.StandardOutput.ReadToEndAsync();
            var errori = processo.StandardError.ReadToEndAsync();
            const int limite = 60000;
            var tempo = Stopwatch.StartNew();
            while (_piccoMemoria.HasValue && tempo.ElapsedMilliseconds < limite && !processo.WaitForExit(100))
            {
                try
                {
                    processo.Refresh();
                    _piccoMemoria = Math.Max(_piccoMemoria.Value, processo.PeakWorkingSet64);
                    _piccoTempDb = Math.Max(_piccoTempDb, _db.SpazioTemporaneo());
                }
                catch (InvalidOperationException) when (processo.HasExited) { break; }
            }
            if (!processo.WaitForExit((int)Math.Max(0, limite - tempo.ElapsedMilliseconds)))
            {
                processo.Kill();
                processo.WaitForExit();
                throw new InvalidDataException("Timeout dell'ETL.");
            }

            string console = uscita.Result + errori.Result;
            VerificaRiservatezza(uscita.Result);
            VerificaRiservatezza(errori.Result);
            VerificaEsito(console, processo.ExitCode);
            if (processo.ExitCode == 1)
                VerificaEsito(errori.Result, 1);
            return (processo.ExitCode, console);
        }

        private static void VerificaEsito(string testo, int codice)
        {
            string esito = codice == 0 ? "CONCLUSIONE PROCEDURA" : "FALLIMENTO PROCEDURA";
            if (!testo.Contains(esito) || Regex.Matches(testo, "CONCLUSIONE PROCEDURA|FALLIMENTO PROCEDURA").Count != 1)
                throw new InvalidDataException("Esito finale mancante o contraddittorio.");
            if (Regex.Matches(testo, "recupero=").Count != (codice == 1 ? 1 : 0))
                throw new InvalidDataException("Indicazione di recupero mancante, duplicata o inattesa.");
        }

        private static string UltimoEvento(string log)
        {
            string[] righe = log.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return Array.FindLast(righe, r => r.Contains("PROCEDURA - ")) ?? "nessun esito";
        }

        private void Superato(string caso, params int[] codici)
        {
            _superati++;
            string esito = codici.Length == 0 ? "verifica SQL" : "exit " + string.Join(", ", codici);
            Console.WriteLine($"[PASS] {_argomenti} - {caso} - {esito}");
            string riepilogo = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
            if (!string.IsNullOrEmpty(riepilogo))
                File.AppendAllText(riepilogo, $"- ✅ {caso} (`{_argomenti}`, {esito})\n");
        }
    }
}
