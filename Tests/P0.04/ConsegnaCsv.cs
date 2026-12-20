using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ETL.TariUtentiSepi.Classi;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal static partial class Program
    {
        private static IEnumerable<(string Nome, Action<Prova> Esegue)> ProveConsegna()
        {
            const string solo = "modalita_consegna=solo_csv";
            const string passi = "connessione registro-" + Ultimo + " rilascio";
            static void Configura(Prova p, string opzioni)
            {
                string testo = File.ReadAllText(p.Ini).Replace("separatore_terminale_csv=false",
                    "separatore_terminale_csv=true\n" + opzioni);
                File.WriteAllText(p.Ini, testo);
            }

            static void Prepara(Prova p, string opzioni = "", int record = 3)
            {
                Configura(p, opzioni);
                File.WriteAllText(p.FileLotto, Csv("A", record));
                File.SetLastWriteTimeUtc(p.FileLotto, DateTime.UtcNow.AddMinutes(-5));
            }

            static LottoValidato Leggi(Prova p, Esecuzione traccia)
            {
                p.Db.Configurazione = new Configurazione(p.Ini);
                VerificaCondizione(p.Db.Configurazione.Legge(out _), "configurazione di prova respinta");
                traccia.Seleziona(Ultimo, Path.GetFileName(p.FileLotto));
                return new SorgenteSepi(p.Db.Configurazione, traccia).Acquisisci(Ultimo,
                    lettore => TrasformatoreSepi.Leggi(lettore, ';', true, traccia));
            }

            static void Rifiuta(Prova p, string errore)
            {
                p.Verifica(1, passi, errore, "-a -p", parserReale: true);
                VerificaCondizione(p.Output.Contains("categoria=IntegritaSorgente") &&
                    !p.Output.Contains("inizio scrittura") && p.Output.Contains(" caricate=0 "), "caricamento non bloccato");
            }

            static void DeveRifiutare(Action azione)
            {
                try { azione(); }
                catch (ErroreProcedura) { return; }
                throw new Exception("lotto non valido accettato");
            }

            yield return ("P2.02 - Lotto vincolato a tentativo e singola pubblicazione", p =>
            {
                Prepara(p);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 3));
                Esecuzione traccia = new();
                LottoValidato lotto = Leggi(p, traccia);
                Esecuzione altro = new();
                altro.Seleziona(Ultimo, "test_20261217_sepi.csv");
                DeveRifiutare(() => lotto.IniziaPubblicazione(altro));
                lotto.IniziaPubblicazione(traccia);
                DeveRifiutare(() => lotto.IniziaPubblicazione(traccia));
            });
            yield return ("P2.02 - Un secondo manifest errato invalida il lotto precedente", p =>
            {
                Prepara(p);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 3));
                Esecuzione traccia = new();
                LottoValidato primo = Leggi(p, traccia);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 4));
                DeveRifiutare(() => Leggi(p, traccia));
                using var sql = new PubblicatoreSql(p.Db.Configurazione.Accesso, null, traccia);
                DeveRifiutare(() => sql.Pubblica(primo));
            });

            foreach (var caso in new (string Nome, string Opzioni)[]
            {
                ("modalità vuota", "modalita_consegna="),
                ("modalità sconosciuta", "modalita_consegna=" + Riservato),
                ("modalità duplicata", solo + "\nMODALITA_CONSEGNA=manifest"),
                ("sezione duplicata", solo + "\n[aggiornamenti]\nmodalita_consegna=manifest"),
                ("attesa senza solo_csv", "stabilita_csv_secondi=60"),
                ("attesa nulla", solo + "\nstabilita_csv_secondi=0"),
                ("attesa negativa", solo + "\nstabilita_csv_secondi=-1"),
                ("attesa duplicata", solo + "\nstabilita_csv_secondi=1\nstabilita_csv_secondi=2")
            })
                yield return ("Consegna INI rifiutata, " + caso.Nome, p =>
                {
                    Configura(p, caso.Opzioni);
                    p.Verifica(1, "", "categoria=Configurazione", logAtteso: false);
                });

            // L'estensione è configurabile. Il suffisso del manifest si aggiunge al nome completo.
            foreach (bool transitoria in new[] { false, true })
            {
                string modalita = transitoria ? solo : "modalita_consegna=manifest";
                void ConsegnaTesto(Prova p, string testo)
                {
                    Configura(p, modalita);
                    File.WriteAllText(p.Ini, File.ReadAllText(p.Ini).Replace("estensione=.csv", "estensione=.txt")
                        .Replace("codifica_csv=utf-8", "codifica_csv=windows-1252"));
                    string file = Path.ChangeExtension(p.FileLotto, ".txt");
                    Consegna(file, Ultimo, testo);
                    if (transitoria)
                        File.Delete(file + ".manifest");
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
                }

                yield return ($"P1.03 tracciato .txt in {modalita}", p =>
                {
                    ConsegnaTesto(p, Csv("A", 3));
                    Esecuzione traccia = new();
                    Leggi(p, traccia);
                    VerificaCondizione(traccia.ConManifest == !transitoria && traccia.Validate == 3,
                        "controllo della consegna .txt inatteso");
                });
                yield return ($"P1.03 tracciato .txt con colonna aggiuntiva in {modalita}", p =>
                {
                    ConsegnaTesto(p, Csv("A", 3).Replace(";\n", ";" + Riservato + ";\n"));
                    p.Verifica(1, passi, "attese 30 colonne, trovate 31", transitoria ? "-a -p" : "-a",
                        parserReale: true);
                    VerificaCondizione(p.Stderr.Contains("file_sha256=") && !p.Output.Contains("inizio scrittura") &&
                        p.Stderr.Contains("categoria=Validazione lette=0 validate=0 caricate=0 scartate=0") &&
                        p.Stderr.Contains("recupero=Correggere"), "intestazione .txt accettata o log non conforme");
                });
            }

            yield return ("Manifest predefinito assente, nessun ripiego sul lotto precedente", p =>
            {
                p.CreaLotti();
                Prepara(p);
                Rifiuta(p, "manifest del lotto assente");
            });
            yield return ("UTF-8 con BOM, CRLF e righe bianche inclusi nell'impronta", p =>
            {
                Prepara(p, "modalita_consegna=manifest");
                File.WriteAllText(p.FileLotto, Csv("A", 500).Replace("\n", "\r\n\r\n"), new UTF8Encoding(true));
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 500)
                    .Replace("\n", "\r\n"));
                Esecuzione traccia = new();
                Leggi(p, traccia);
                VerificaCondizione(traccia.ConManifest == true && traccia.Validate == 500, "conteggio UTF-8 inatteso");
            });
            yield return ("Windows-1252 e SHA-256 esadecimale minuscolo", p =>
            {
                Prepara(p);
                File.WriteAllText(p.Ini, File.ReadAllText(p.Ini).Replace("utf-8", "windows-1252"));
                Consegna(p.FileLotto, Ultimo, Csv("A", 2));
                string file = p.FileLotto + ".manifest";
                File.WriteAllText(file, File.ReadAllText(file).TrimEnd().ToLowerInvariant().Replace("sepi1", "SEPI1"));
                Esecuzione traccia = new();
                Leggi(p, traccia);
                VerificaCondizione(traccia.ConManifest == true && traccia.Validate == 2, "conteggio Windows-1252 inatteso");
            });
            yield return ("CSV troncato dopo 95 record su 100", p =>
            {
                Prepara(p, record: 95);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, Encoding.UTF8.GetBytes(Csv("A", 100)), 100));
                Rifiuta(p, "dimensione CSV diversa");
            });
            yield return ("CSV integro ma 95 record contro 100 attesi, dati invalidati", p =>
            {
                Prepara(p, record: 95);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 100));
                Rifiuta(p, "attesi=100, validati=95");
                try { Leggi(p, new Esecuzione()); }
                catch (ErroreProcedura) { return; }
                throw new Exception("dati parziali riutilizzati");
            });
            yield return ("CSV cambiato a parità di byte e record", p =>
            {
                Prepara(p);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, Encoding.UTF8.GetBytes(Csv("B", 3)), 3));
                Rifiuta(p, "SHA-256 del CSV diverso");
            });
            yield return ("Manifest di un altro lotto", p =>
            {
                Prepara(p);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest("20261216", File.ReadAllBytes(p.FileLotto), 3));
                Rifiuta(p, "lotto del manifest");
            });
            string valido = Manifest(Ultimo, new byte[] { 1 }, 3);
            foreach (var caso in new (string Nome, string Testo)[]
            {
                ("vuoto", ""), ("sovradimensionato", new string('A', 129)), ("due righe", valido + Riservato),
                ("record zero", valido.Replace(";3;", ";0;")), ("overflow", valido.Replace(";3;", ";2147483648;")),
                ("impronta non esadecimale", valido.Substring(0, valido.Length - 2) + "G"),
                ("versione non supportata", valido.Replace("SEPI1", "SEPI2"))
            })
                yield return ("Nessun ripiego in solo_csv con manifest " + caso.Nome, p =>
                {
                    Prepara(p, solo);
                    File.WriteAllText(p.FileLotto + ".manifest", caso.Testo);
                    Rifiuta(p, "manifest");
                });

            yield return ("Solo CSV esplicito, file stabile e manifest assente", p =>
            {
                Prepara(p, solo);
                Esecuzione traccia = new();
                Leggi(p, traccia);
                VerificaCondizione(traccia.ConManifest == false && traccia.Validate == 3 &&
                    p.Db.Configurazione.StabilitaSoloCsvSecondi == 60, "modalità transitoria inattesa");
            });
            yield return ("Solo CSV, attesa configurata non trascorsa", p =>
            {
                Prepara(p, solo + "\nstabilita_csv_secondi=900");
                Rifiuta(p, "CSV non ancora stabile");
            });
            yield return ("Solo CSV, modifica futura", p =>
            {
                Prepara(p, solo);
                File.SetLastWriteTimeUtc(p.FileLotto, DateTime.UtcNow.AddHours(1));
                Rifiuta(p, "CSV non ancora stabile");
            });
            yield return ("Solo CSV, manifest presente prevale", p =>
            {
                Prepara(p, solo);
                File.WriteAllText(p.FileLotto + ".manifest", Manifest(Ultimo, File.ReadAllBytes(p.FileLotto), 3));
                Esecuzione traccia = new();
                Leggi(p, traccia);
                VerificaCondizione(traccia.ConManifest == true, "manifest ignorato");
            });
        }
    }
}
