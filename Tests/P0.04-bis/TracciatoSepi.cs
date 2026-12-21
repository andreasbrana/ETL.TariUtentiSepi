using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void VerificaP103()
        {
            const string lotto = "20260902";
            string file = Path.Combine(_cartella, $"test_{lotto}_sepi.csv");
            string manifest = file + ".manifest";
            string ini = File.ReadAllText(Ini).Replace("percentuale=25", "percentuale=10");
            var windows = Encoding.GetEncoding(1252);
            string csv = Csv("B", 3);
            File.WriteAllText(Ini, ini);
            Carica("P1.03 - Riferimento da 100 record", "20260901", "A", 100, 1);

            PreparaCsv(null, null);
            File.WriteAllText(file + ".part", csv, windows);
            RifiutaConsegna("P1.03 - Solo file temporaneo", "nessun aggiornamento disponibile", sorgente: false);

            foreach (string modalita in new[] { "manifest", "solo_csv" })
            {
                string opzioni = ini.Replace("[AGGIORNAMENTI]", $"[AGGIORNAMENTI]\nmodalita_consegna={modalita}");
                void Rifiuta(string caso, byte[] bytes, string errore, string codifica = "windows-1252")
                {
                    File.WriteAllText(Ini, opzioni.Replace("windows-1252", codifica));
                    File.WriteAllBytes(file, bytes);
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
                    if (modalita == "manifest")
                        File.WriteAllText(manifest, Manifest(lotto, bytes, 3));
                    else
                        File.Delete(manifest);

                    string utenti = _db.Utenti(), registro = _db.Registro();
                    File.Delete(Log);
                    string log = VerificaProcesso(1, errore);
                    string finale = UltimoEvento(log);
                    if (log.Contains("inizio scrittura") || !finale.Contains("controllo=" + modalita) ||
                        !finale.Contains("caricate=0") || !finale.Contains("recupero=Correggere") ||
                        utenti != _db.Utenti() || registro != _db.Registro())
                        throw new InvalidDataException("Rifiuto del flusso non conforme in " + modalita);
                    Superato($"P1.03 - {modalita} - {caso}", 1);
                }

                // Alterare allo stesso modo intestazione e record. Il manifest descrive i byte
                // effettivi per dimostrare che l'integrità del trasferimento non basta.
                string[] righe = csv.TrimEnd('\n').Split('\n');
                string mancanti = string.Join("\n", righe.Select(r => r.Substring(r.IndexOf(';') + 1)));
                Rifiuta("Colonna mancante", windows.GetBytes(mancanti), "manca la colonna attesa");
                string extra = string.Join("\n", righe.Select(r => r + Riservato + ";"));
                Rifiuta("Colonna aggiuntiva", windows.GetBytes(extra), "attese 30 colonne, trovate 31");
                Rifiuta("Ultima riga parziale", windows.GetBytes(Csv("B", 2) + Riservato),
                    "riga CSV 4: separatore terminale obbligatorio assente");
                Rifiuta("BOM UTF-8 inatteso", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(),
                    "BOM del file CSV incompatibile");
                Rifiuta("Windows-1252 in luogo di UTF-8", windows.GetBytes(csv), "sequenza di byte non valida", "utf-8");
                Rifiuta("UTF-8 interrotto dopo un record valido",
                    Encoding.UTF8.GetBytes(csv).Concat(new byte[] { 0xE2, 0x82 }).ToArray(),
                    "sequenza UTF-8 incompleta", "utf-8");
            }

            File.WriteAllText(Ini, ini.Replace("[AGGIORNAMENTI]", "[AGGIORNAMENTI]\nmodalita_consegna=solo_csv"));
            const string nome = "\t\"Città d’Oro ' ^*+_:\u00A0";
            string completo = Csv("B", 100).Replace("Città ’Test’;;", "Città ’Test’;" + nome + ";");
            byte[] dati = windows.GetBytes(completo);
            void PreparaStabile()
            {
                File.WriteAllBytes(file, dati);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
                File.Delete(manifest);
            }

            PreparaStabile();
            VerificaAttesaConsegna("Trasferimento ripreso durante l'attesa", "CSV modificato dopo la lettura",
                () => File.AppendAllText(file, Riservato, windows));
            PreparaStabile();
            VerificaAttesaConsegna("Manifest tardivo durante l'attesa", "manifest arrivato dopo l'inizio",
                () => File.WriteAllText(manifest, Manifest(lotto, windows.GetBytes(Csv("B", 99)), 99)));
            RifiutaConsegna("P1.03 - Manifest tardivo errato al rilancio", "dimensione CSV diversa");
            File.WriteAllText(manifest, Manifest(lotto, dati, 100));
            VerificaConsegna("P1.03 - Manifest corretto al rilancio e testo letterale", lotto, "B", 2, "controllo=manifest");
            if ((string)_db.Valore("SELECT nome FROM tari_utenti_sepi.UTENTI WHERE codice_soggetto = 'B0000001'") != nome)
                throw new InvalidDataException("Testo sintetico alterato durante il caricamento.");

            // Gli stessi 95 record sono un prefisso valido dei 100 prodotti. La riduzione
            // del 5% rientra nella soglia del 10%. Solo il riscontro esterno svela il taglio.
            const string nuovo = "20260903";
            file = Path.Combine(_cartella, $"test_{nuovo}_sepi.csv");
            manifest = file + ".manifest";
            PreparaCsv(nuovo, Csv("C", 100));
            File.WriteAllText(file, Csv("C", 95), windows);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
            RifiutaConsegna("P1.03 - 95 righe su 100 con manifest in solo_csv", "dimensione CSV diversa");
            File.Move(manifest, manifest + ".attesa");
            File.Delete(Log);
            string avviso = VerificaProcesso(0, "AVVISO solo_csv, garanzie ridotte, completezza non verificabile");
            if (Regex.Matches(avviso, "AVVISO solo_csv").Count != 1 ||
                avviso.IndexOf("AVVISO solo_csv", StringComparison.Ordinal) >= avviso.IndexOf("inizio scrittura", StringComparison.Ordinal) ||
                !UltimoEvento(avviso).Contains("controllo=solo_csv"))
                throw new InvalidDataException("Avviso sulle garanzie ridotte assente, tardivo o duplicato.");
            _db.VerificaCaricamento(nuovo, "C", 95, 3);
            VerificaPubblicazione(avviso, nuovo, 95);
            Superato("P1.03 - Limite di solo_csv, 95 righe stabili senza manifest", 0);

            File.Move(manifest + ".attesa", manifest);
            VerificaInvarianzaDopoConsegna();
        }

        private void VerificaInvarianzaDopoConsegna()
        {
            string utenti = _db.Utenti(), registro = _db.Registro();
            File.Delete(Log);
            string log = VerificaProcesso(0, "lotto già acquisito");
            if (log.Contains("inizio lettura") || !UltimoEvento(log).Contains("lette=0 validate=0 caricate=0") ||
                utenti != _db.Utenti() || registro != _db.Registro())
                throw new InvalidDataException("Un controllo arrivato dopo il commit ha riaperto il lotto.");
            Superato("P1.03 - Manifest successivo al commit, duplicato invariato", 0);
        }

        private void VerificaAttesaConsegna(string caso, string errore, Action modifica, string risorsa = Risorsa)
        {
            string utenti = _db.Utenti(), registro = _db.Registro();
            File.Delete(Log);
            BloccaRisorsa(risorsa);
            var processo = Task.Run(EsegueProcesso);
            try
            {
                // Il processo ha letto il CSV ed è in coda sulla risorsa di prova.
                AttendeProcessi(1);
                modifica();
            }
            finally
            {
                SbloccaRisorsa(risorsa);
                processo.GetAwaiter().GetResult();
            }
            string log = LeggeLog(), finale = UltimoEvento(log);
            VerificaTraccia(log, processo.Result.Testo, 1);
            if (processo.Result.Codice != 1 || !finale.Contains(errore) || log.Contains("preparazione_ms=") ||
                !finale.Contains("categoria=IntegritaSorgente lette=100 validate=100 caricate=0 scartate=0") ||
                !finale.Contains("recupero=Correggere") || utenti != _db.Utenti() || registro != _db.Registro())
                throw new InvalidDataException("Consegna variata durante l'attesa del blocco. " + finale);
            VerificaRilascio();
            Superato((risorsa == Risorsa ? "P1.03 - " : "P2.03 - ") + caso, 1);
        }
    }
}
