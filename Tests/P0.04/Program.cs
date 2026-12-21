using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ETL.TariUtentiSepi.Classi;
using Applicazione = it.pisa.comune.ambiente.sepi.ImportazioneUtenzeTari.Program;

namespace ETL.TariUtentiSepi.Tests
{
    internal static partial class Program
    {
        private const string Riservato = "VALORE_SINTETICO_DA_NON_REGISTRARE";
        private const string Ultimo = "20261217";

        private sealed class SessioneSimulata : ISessionePubblicazione
        {
            public IConfigurazione Configurazione;
            public Esecuzione Tentativo;
            public readonly List<string> Passi = new();
            public bool Disponibile = true;
            public bool Acquisito;
            public Action VerificaRegistro;
            public Action Scrittura;
            public Action Rilascio;

            public void Apri()
            {
                Passi.Add("connessione");
                if (!Disponibile)
                    throw new ErroreProcedura("database non disponibile");
            }

            public bool GiaAcquisito(string lotto)
            {
                Passi.Add("registro-" + lotto);
                VerificaRegistro?.Invoke();
                return Acquisito;
            }

            public (EsitoImportazione Esito, int Cardinalita) Pubblica(LottoValidato lotto)
            {
                Passi.Add("scrittura");
                lotto.IniziaPubblicazione(Tentativo);
                Scrittura?.Invoke();
                return Acquisito ? (EsitoImportazione.GiaAcquisito, 0) : (EsitoImportazione.Importato, lotto.Conteggio);
            }

            public void Dispose()
            {
                Passi.Add("rilascio");
                Rilascio?.Invoke();
            }
        }

        private sealed class SorgenteSimulata : ISorgenteSepi
        {
            private readonly SorgenteSepi _cartella;
            private readonly Esecuzione _tentativo;
            private readonly List<string> _passi;
            private readonly Action _lettura;

            public SorgenteSimulata(IOpzioniSorgente opzioni, Esecuzione tentativo, List<string> passi, Action lettura)
            {
                _cartella = new SorgenteSepi(opzioni, tentativo);
                _tentativo = tentativo;
                _passi = passi;
                _lettura = lettura;
            }

            public string Seleziona(out string nomeFile) => _cartella.Seleziona(out nomeFile);

            public LottoValidato Acquisisci(string lotto, Func<TextReader, RigheTrasformate> trasforma)
            {
                _passi.Add("utenze-" + lotto);
                _passi.Add("lettura");
                _tentativo.IniziaLettura();
                _lettura?.Invoke();
                using var lettore = new StringReader(FlussoSintetico.Csv("A", 3).Replace(";\n", "\n"));
                return new LottoValidato(lotto, trasforma(lettore), () => { });
            }
        }

        private sealed class Prova : IDisposable
        {
            private readonly string _cartella = Path.Combine(Path.GetTempPath(), "P004-" + Guid.NewGuid().ToString("N"));
            public readonly SessioneSimulata Db = new();
            public Action Lettura;
            public readonly List<string> Schede = new();
            public Action<string> Registrazione;
            public string Ini => Path.Combine(_cartella, "prova.ini");
            public string Log => Path.Combine(_cartella, "prova.log");
            public string Flussi => Path.Combine(_cartella, "csv");
            public string FileLotto => Path.Combine(Flussi, $"test_{Ultimo}_sepi.csv");
            public string Output { get; private set; }
            public string Stderr { get; private set; }

            public Prova()
            {
                Directory.CreateDirectory(Flussi);
                File.WriteAllText(Ini, $@"[LOG]
file={Log}
[AGGIORNAMENTI]
percorso={Flussi}
prefisso=test_
suffisso=_sepi
estensione=.csv
separatore_csv=;
codifica_csv=utf-8
separatore_terminale_csv=false
[DATABASE]
server=esempio.invalid
nome=prova
schema=prova
autenticazione=windows");
            }

            public void VerificaAccessoRespinto(string opzioni, string messaggio)
            {
                File.WriteAllText(Ini, File.ReadAllText(Ini).Replace("autenticazione=windows", opzioni));
                Verifica(1, "", messaggio, "-a -p", logAtteso: false);
                VerificaCondizione(!File.Exists(Log), "accesso al log con configurazione respinta");
            }

            public void CreaLotti()
            {
                File.WriteAllText(FileLotto, Riservato);
                File.WriteAllText(Path.Combine(Flussi, "test_20261216_sepi.csv"), "");
                File.WriteAllText(Path.Combine(Flussi, "test_20261232_sepi.csv"), "");
                File.WriteAllText(Path.Combine(Flussi, "test_20261218_extra_sepi.csv"), "");
                File.WriteAllText(Path.Combine(Flussi, "test_x_sepi.csv"), "");
            }

            public void BloccaLog()
            {
                File.Delete(Log);
                Directory.CreateDirectory(Log);
            }

            public void Verifica(int atteso, string passi, string messaggio, string argomenti = "-a",
                bool logAtteso = true, bool parserReale = false)
            {
                using StringWriter console = new(), diagnostica = new();
                TextWriter uscita = Console.Out;
                TextWriter errori = Console.Error;
                int codice;
                try
                {
                    Console.SetOut(console);
                    Console.SetError(diagnostica);
                    codice = Applicazione.Esegue(argomenti.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries),
                        (c, e) =>
                        {
                            Db.Configurazione = c;
                            Db.Tentativo = e;
                            return Db;
                        }, Ini, parserReale ? null : (opzioni, e) => new SorgenteSimulata(opzioni, e, Db.Passi, Lettura),
                        scheda =>
                        {
                            Registrazione?.Invoke(scheda);
                            Schede.Add(scheda);
                        });
                }
                finally
                {
                    Console.SetOut(uscita);
                    Console.SetError(errori);
                }

                VerificaCondizione(codice == atteso, $"codice {codice}, atteso {atteso}");
                string eseguiti = string.Join(" ", Db.Passi);
                VerificaCondizione(eseguiti == passi, $"passi eseguiti [{eseguiti}], attesi [{passi}]");
                Stderr = diagnostica.ToString();
                string output = Output = console.ToString() + Stderr;
                VerificaCondizione(atteso == 0 ? Stderr.Length == 0 :
                    Regex.Matches(Stderr, "FALLIMENTO PROCEDURA").Count == 1 &&
                    Regex.Matches(Stderr, "recupero=").Count == 1 && !console.ToString().Contains("FALLIMENTO PROCEDURA"),
                    "esito o istruzione di recupero mancante, duplicata o sul canale errato");
                VerificaCondizione(output.Contains(messaggio), "messaggio assente in console");
                VerificaCondizione(!output.Contains(Riservato) && !output.Contains(_cartella), "dato riservato in console");
                if (argomenti != "-?")
                {
                    VerificaCondizione(output.Contains("codice=" + atteso) && output.Contains(" scartate=") &&
                        output.Contains(" categoria=") == (atteso == 1), "riepilogo o categoria incoerente");
                    VerificaTraccia(output);
                }
                if (atteso != 0)
                    VerificaCondizione(!output.Contains("CONCLUSIONE PROCEDURA"), "falso successo in console");

                if (!logAtteso)
                    return;

                string log = File.ReadAllText(Log);
                VerificaCondizione(log.Contains(messaggio) && !log.Contains(Riservato) && !log.Contains(_cartella),
                    "diagnostica del log errata");
                if (atteso == 1)
                    VerificaCondizione(log.Contains(Stderr), "esiti diversi in stderr e log");
                VerificaCondizione(VerificaTraccia(log) == VerificaTraccia(output), "GUID diversi fra log e console");
                VerificaCondizione(log.Contains(argomenti == "-a -p" ? "|P|" : "| |"), "indicatore lancio errato");
                string esito = atteso == 0 ? "CONCLUSIONE PROCEDURA" : "FALLIMENTO PROCEDURA";
                string contrario = atteso == 0 ? "FALLIMENTO PROCEDURA" : "CONCLUSIONE PROCEDURA";
                foreach (string testo in new[] { output, log })
                {
                    VerificaCondizione(testo.Contains(esito) && !testo.Contains(contrario), "esito finale incoerente");
                    VerificaCondizione(testo.IndexOf(esito, StringComparison.Ordinal) == testo.LastIndexOf(esito, StringComparison.Ordinal),
                        "esito finale duplicato");
                    if (atteso != 0 || Db.Acquisito)
                        VerificaCondizione(!testo.Contains("FINE AGGIORNAMENTO"), "falso aggiornamento completato");
                }
            }

            public void Dispose() => Directory.Delete(_cartella, recursive: true);
        }

        private static Guid VerificaTraccia(string testo)
        {
            Guid? esecuzione = null;
            long durata = 0;
            foreach (string riga in testo.Split('\n'))
            {
                if (!riga.Contains("|P|") && !riga.Contains("| |"))
                    continue;
                var match = Regex.Match(riga, @"\|[ P]\| esecuzione=([0-9a-f-]{36}) durata_ms=(\d+) ");
                VerificaCondizione(match.Success, "evento senza identificativo o durata");
                Guid id = Guid.Parse(match.Groups[1].Value);
                long ms = long.Parse(match.Groups[2].Value);
                VerificaCondizione(id != Guid.Empty && (esecuzione == null || esecuzione == id) && ms >= durata,
                    "identificativo incoerente o durata decrescente");
                esecuzione = id;
                durata = ms;
            }
            return esecuzione ?? throw new Exception("nessun evento tracciato");
        }

        private static void VerificaCondizione(bool condizione, string errore)
        {
            if (!condizione)
                throw new Exception(errore);
        }

        private static int Main()
        {
            const string soloConnessione = "connessione rilascio";
            const string registro = "connessione registro-" + Ultimo;
            const string lettura = registro + " utenze-" + Ultimo + " lettura";
            const string scrittura = lettura + " scrittura rilascio";

            var tentativo = (Lotto: Ultimo, Id: Guid.NewGuid(), Attese: 3);
            static void Esito((string Messaggio, int? Caricate, Recupero Azione) risultato, string atteso, int? caricate = null,
                Recupero azione = Recupero.Verificare) =>
                VerificaCondizione(risultato.Messaggio.Contains(atteso) && risultato.Caricate == caricate && risultato.Azione == azione,
                    $"esito commit inatteso, atteso {atteso}");

            var casi = new (string Nome, Action<Prova> Esegue)[]
            {
                ("Distinzione fra esecuzioni dello stesso lotto", p =>
                {
                    p.CreaLotti();
                    p.Verifica(0, scrittura, "lette=3 validate=3 caricate=3 scartate=0");
                    VerificaCondizione(p.Output.Contains($"lotto={Ultimo} file=test_{Ultimo}_sepi.csv"), "nome tecnico assente");
                    using Prova altra = new();
                    altra.CreaLotti();
                    altra.Db.Acquisito = true;
                    altra.Verifica(0, registro + " rilascio", "lette=0 validate=0 caricate=0 scartate=0", "-a -p");
                    VerificaCondizione(VerificaTraccia(p.Output) != VerificaTraccia(altra.Output), "GUID riutilizzato");
                }),
                ("Nome file libero protetto con impronta", p =>
                {
                    File.WriteAllText(p.Ini, File.ReadAllText(p.Ini).Replace("prefisso=test_", "prefisso=" + Riservato));
                    File.WriteAllText(Path.Combine(p.Flussi, $"{Riservato}{Ultimo}_sepi.csv"), "");
                    p.Db.Acquisito = true;
                    p.Verifica(0, registro + " rilascio", "file_sha256=");
                    VerificaCondizione(Regex.IsMatch(p.Output, @"file_sha256=[0-9A-F]{64} "), "impronta assente");
                }),
                ("Fallimento prima del log senza parametri in chiaro", p =>
                    p.Verifica(1, "", "categoria=Argomenti", Riservato, false)),
                ("Registro indisponibile, lotto identificato senza lettura", p =>
                {
                    p.CreaLotti();
                    p.Db.VerificaRegistro = () => throw new IOException(Riservato);
                    p.Verifica(1, registro + " rilascio", "categoria=Registro lette=0 validate=0 caricate=0 scartate=0");
                    VerificaCondizione(p.Output.Contains($"lotto={Ultimo}"), "lotto assente");
                }),
                ("Rilascio fallito dopo commit, conteggi confermati", p =>
                {
                    p.CreaLotti();
                    p.Db.Rilascio = () => throw new IOException(Riservato);
                    p.Verifica(1, scrittura, "categoria=Rilascio lette=3 validate=3 caricate=3 scartate=0");
                }),
                ("Guida", p => p.Verifica(0, "", "Usa:", "-?", false)),
                ("Argomenti assenti", p => p.Verifica(1, "", "Parametri non inseriti", "", false)),
                ("Parametri errati", p => p.Verifica(1, "", "Parametri non corretti", "-p", false)),
                ("INI assente", p =>
                {
                    File.Delete(p.Ini);
                    p.Verifica(1, "", "File di configurazione non trovato", logAtteso: false);
                }),
                ("INI non valido", p =>
                {
                    File.WriteAllText(p.Ini, File.ReadAllText(p.Ini).Replace("utf-8", "utf-16"));
                    p.Verifica(1, "", "codifica_csv", "-a -p", false);
                }),
                ("INI precedente con password in chiaro", p =>
                    p.VerificaAccessoRespinto("utente=prova\nPaSsWoRd=" + Riservato, "Password in chiaro vietata")),
                ("Autenticazione mancante", p =>
                    p.VerificaAccessoRespinto("", "DATABASE-autenticazione")),
                ("Autenticazione sconosciuta senza ripiego", p =>
                    p.VerificaAccessoRespinto("autenticazione=" + Riservato, "DATABASE-autenticazione")),
                ("Autenticazione Windows con login SQL", p =>
                    p.VerificaAccessoRespinto("autenticazione=windows\nutente=" + Riservato, "incompatibile")),
                ("Autenticazione Windows con file DPAPI", p =>
                    p.VerificaAccessoRespinto("autenticazione=windows\nfile_password=test.dpapi", "incompatibile")),
                ("Autenticazione SQL senza utente", p =>
                    p.VerificaAccessoRespinto("autenticazione=sql\nfile_password=test.dpapi", "DATABASE-utente")),
                ("Autenticazione SQL senza segreto protetto", p =>
                    p.VerificaAccessoRespinto("autenticazione=sql\nutente=" + Riservato, "DATABASE-file_password")),
                ("File SQL in chiaro", p =>
                    p.VerificaAccessoRespinto("autenticazione=sql\nutente=prova\nfile_password=password.txt", ".dpapi")),
                ("Opzione TLS non consentita", p =>
                    p.VerificaAccessoRespinto("autenticazione=windows\nTrustServerCertificate=true", "non riconosciuto")),
                ("Parametro di autenticazione ambiguo", p =>
                    p.VerificaAccessoRespinto("autenticazione=windows\nAUTENTICAZIONE=sql", "duplicato")),
                ("Sezione DATABASE duplicata", p =>
                    p.VerificaAccessoRespinto("autenticazione=windows\n[database]\npassword=" + Riservato, "duplicata")),
                ("Connessione Windows cifrata senza segreti", p =>
                {
                    Configurazione configurazione = new(p.Ini);
                    VerificaCondizione(configurazione.Legge(out _), "configurazione Windows respinta");
                    var opzioni = configurazione.Accesso.Opzioni(15);
                    VerificaCondizione(opzioni.IntegratedSecurity && opzioni.Encrypt &&
                        !opzioni.TrustServerCertificate && !opzioni.PersistSecurityInfo &&
                        opzioni.UserID == "" && opzioni.Password == "", "opzioni Windows errate");
                }),
                ("Connessione SQL con separatori e riconnessione protetta", p =>
                {
                    const string server = "esempio.invalid;Encrypt=False;TrustServerCertificate=True";
                    string[] righe = { "[DATABASE]", "server=" + server, "nome=prova", "schema=prova",
                        "autenticazione=sql", "utente=" + Riservato, "file_password=test.dpapi" };
                    var accesso = AccessoDatabase.Legge(righe, p.Ini);
                    foreach (int timeout in new[] { 15, 5 })
                    {
                        var opzioni = new SqlConnectionStringBuilder(accesso.Opzioni(timeout).ConnectionString);
                        VerificaCondizione(opzioni.DataSource == server && opzioni.Encrypt &&
                            !opzioni.IntegratedSecurity && !opzioni.TrustServerCertificate && !opzioni.PersistSecurityInfo &&
                            !opzioni.Pooling && !opzioni.Enlist && opzioni.ConnectRetryCount == 0 &&
                            opzioni.ConnectTimeout == timeout && !opzioni.ConnectionString.Contains(Riservato) &&
                            opzioni.Password == "", "opzioni SQL non sicure");
                    }
                }),
                ("Log non scrivibile all'avvio", p =>
                {
                    Directory.CreateDirectory(p.Log);
                    p.Verifica(1, "", "scrittura del file di log", logAtteso: false);
                }),
                ("Connessione rifiutata", p =>
                {
                    p.Db.Disponibile = false;
                    p.Verifica(1, soloConnessione, "database non disponibile");
                }),
                ("Cartella non presente", p =>
                {
                    Directory.Delete(p.Flussi);
                    p.Verifica(1, soloConnessione, "cartella aggiornamenti non presente");
                }),
                ("Cartella vuota", p => p.Verifica(1, soloConnessione, "nessun aggiornamento disponibile")),
                ("Nessun nome valido", p =>
                {
                    File.WriteAllText(Path.Combine(p.Flussi, "test_20260229_sepi.csv"), "");
                    p.Verifica(1, soloConnessione, "nessun aggiornamento disponibile", "-a -p");
                }),
                ("Ultimo lotto già acquisito, nessun recupero di lotti vecchi", p =>
                {
                    p.CreaLotti();
                    p.Db.Acquisito = true;
                    p.Verifica(0, registro + " rilascio", "lotto già acquisito");
                }),
                ("Lotto acquisito da un altro processo durante la lettura", p =>
                {
                    p.CreaLotti();
                    p.Lettura = () => p.Db.Acquisito = true;
                    p.Verifica(0, scrittura, "lotto già acquisito, nessuna modifica", "-a -p");
                    VerificaCondizione(p.Output.Contains("lette=3 validate=3 caricate=0 scartate=0"), "duplicato contato come caricato");
                }),
                ("Registro illeggibile, nessuna lettura CSV", p =>
                {
                    p.CreaLotti();
                    p.Db.VerificaRegistro = () => throw new InvalidOperationException(Riservato);
                    p.Verifica(1, registro + " rilascio", "InvalidOperationException", "-a -p");
                }),
                ("Query reale senza connessione, nessuna autorizzazione al caricamento", p =>
                {
                    p.CreaLotti();
                    p.Db.VerificaRegistro = () =>
                    {
                        using PubblicatoreSql db = new(p.Db.Configurazione.Accesso, null, p.Db.Tentativo);
                        db.GiaAcquisito(Ultimo);
                    };
                    p.Verifica(1, registro + " rilascio", "InvalidOperationException");
                }),
                ("CSV non conforme, parser reale", p =>
                {
                    p.CreaLotti();
                    File.WriteAllText(p.FileLotto + ".manifest", FlussoSintetico.Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 1));
                    p.Verifica(1, registro + " rilascio", "manca la colonna attesa", parserReale: true);
                }),
                ("CSV scomparso dopo la ricerca", p =>
                {
                    p.CreaLotti();
                    p.Db.VerificaRegistro = () => File.Delete(p.FileLotto);
                    p.Verifica(1, registro + " rilascio", "FileNotFoundException", parserReale: true);
                }),
                ("Errore di lettura, nessuna scrittura", p =>
                {
                    p.CreaLotti();
                    p.Lettura = () => throw new IOException(Riservato);
                    p.Verifica(1, lettura + " rilascio", "IOException", "-a -p");
                }),
                ("Riduzione di cardinalità oltre soglia", p =>
                {
                    p.CreaLotti();
                    p.Db.Scrittura = () => RegolePubblicazione.VerificaRiduzioneCardinalita(80, 100, 10m);
                    p.Verifica(1, scrittura, "riduzione di cardinalità");
                }),
                ("Prima acquisizione interrotta con tabelle vuote", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 0, (null, null), (false, null, null)),
                        "ripetizione consentita", 0, Recupero.Riprovare)),
                ("Storico assente con dati presenti dopo la riconnessione", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 1, (null, null), (false, null, null)),
                        "esito incerto")),
                ("Lotto presente con identificativo nullo", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 3, (Ultimo, 3), (true, null, 3)),
                        "esito incerto")),
                ("Cardinalità nel registro diversa dal tentativo", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 2, (Ultimo, 2), (true, tentativo.Id, 2)),
                        "esito incerto")),
                ("Lotto confermato seguito da uno snapshot più recente", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 5, ("20261218", 5), (true, tentativo.Id, 3)),
                        "snapshot già superato, non ripetere", 3, Recupero.NonRipetere)),
                ("Lotto assente con snapshot più recente", p =>
                    Esito(RegolePubblicazione.ValutaPubblicazione(tentativo, 5, ("20261218", 5), (false, null, null)),
                        "superato da un lotto successivo, non ripetere", 0, Recupero.NonRipetere)),
                ("Errore di scrittura o commit", p =>
                {
                    p.CreaLotti();
                    p.Db.Scrittura = () => throw new InvalidOperationException(Riservato);
                    p.Verifica(1, scrittura, "InvalidOperationException", "-a -p");
                }),
                ("Errore di rilascio dopo il controllo del registro", p =>
                {
                    p.CreaLotti();
                    p.Db.Acquisito = true;
                    p.Db.Rilascio = () => throw new Exception(Riservato);
                    p.Verifica(1, registro + " rilascio", "errore imprevisto");
                }),
                ("Log non più scrivibile prima del caricamento", p =>
                {
                    p.CreaLotti();
                    p.Lettura = p.BloccaLog;
                    p.Verifica(1, lettura + " rilascio", "scrittura del file di log", logAtteso: false);
                }),
                ("Log non più scrivibile dopo il commit", p =>
                {
                    p.CreaLotti();
                    p.Db.Rilascio = p.BloccaLog;
                    p.Verifica(1, scrittura, "commit già confermato per il lotto " + Ultimo, logAtteso: false);
                    VerificaCondizione(p.Output.Contains("categoria=Log lette=3 validate=3 caricate=3 scartate=0"),
                        "commit confermato assente su stderr");
                }),
                ("Aggiornamento manuale", p =>
                {
                    p.CreaLotti();
                    p.Verifica(0, scrittura, "aggiornamento importato");
                }),
                ("Aggiornamento pianificato", p =>
                {
                    p.CreaLotti();
                    p.Verifica(0, scrittura, "aggiornamento importato", "-a -p");
                })
            };

            casi = casi.Concat(ProveConsegna()).Concat(ProveTimeout()).Concat(ProveRecupero()).Concat(ProveRegistro()).ToArray();
            int falliti = 0;
            foreach (var caso in casi)
            {
                try
                {
                    using Prova prova = new();
                    caso.Esegue(prova);
                    Console.WriteLine($"[PASS] {caso.Nome}");
                }
                catch (Exception errore)
                {
                    falliti++;
                    Console.Error.WriteLine($"[FAIL] {caso.Nome} - {errore.Message}");
                }
            }

            Console.WriteLine($"Test: {casi.Length}, superati: {casi.Length - falliti}, falliti: {falliti}");
            return falliti == 0 ? 0 : 1;
        }
    }
}
