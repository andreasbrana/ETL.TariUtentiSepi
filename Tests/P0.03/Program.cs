using System;
using System.Collections.Generic;
using System.IO;
using System.Data;
using System.Text;
using System.Linq;
using ETL.TariUtentiSepi.Classi;

namespace ETL.TariUtentiSepi.Tests
{
    internal static class Program
    {
        private const char Separatore = ';';
        private static readonly string[] Intestazione =
        {
            "Codice soggetto", "Cognome/Denominazione", "Nome", "Codice Fiscale",
            "Partita IVA", "Indirizzo residenza", "Comune residenza", "CAP residenza",
            "Provincia residenza", "U.I.", "Specie", "Denominazione via", "Civico",
            "Bis", "CAP U.I.", "Domestica/Non domestica", "Data inizio occupazione",
            "Data fine occupazione", "Codice tessera", "Tessera piattaforma", "Codice via",
            "Categoria", "SubCategoria", "Descrizione categoria", "Foglio", "Numero",
            "Subalterno", "NCF", "Fonte aggiornamento NCF", "Superficie"
        };
        private static readonly string Header = string.Join(Separatore.ToString(), Intestazione);

        private static string[] CreaRecord(string nome = "SINTETICO")
        {
            var campi = Enumerable.Repeat(string.Empty, Intestazione.Length).ToArray();
            campi[0] = "00000001";
            campi[2] = nome;
            campi[16] = "29-02-2024";
            return campi;
        }

        private static string Riga(string[] campi) => string.Join(Separatore.ToString(), campi);

        private sealed class Lettura
        {
            public readonly Esecuzione Tentativo;
            public RigheTrasformate Righe;

            public Lettura(Esecuzione tentativo) => Tentativo = tentativo;

            // Anche conservando il risultato precedente, dopo un errore il lettore
            // deve rifiutarlo. Non si azzera Righe nel codice di prova.
            public void VerificaInvalidazione()
            {
                if (Righe != null)
                    Rifiuta(() => Righe.Apri().Dispose());
                using var sessione = new PubblicatoreSql(null, null, Tentativo);
                Rifiuta(() => sessione.Pubblica(null));
            }
        }

        private static void Legge(Lettura utenze, string csv, bool terminale = false)
        {
            utenze.Tentativo.IniziaLettura();
            using var lettore = new StringReader(csv);
            utenze.Righe = TrasformatoreSepi.Leggi(lettore, Separatore, terminale, utenze.Tentativo);
        }

        private static Lettura NuovaUtenza() => new(new Esecuzione());

        private static void Asserisce(bool condizione)
        {
            if (!condizione)
                throw new Exception("Condizione attesa non soddisfatta.");
        }

        private static void Rifiuta(Action azione)
        {
            try
            {
                azione();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            throw new Exception("Attesa InvalidOperationException.");
        }

        private static void RifiutaCsv(string csv, bool terminale = false)
        {
            var utenze = NuovaUtenza();
            Rifiuta(() => Legge(utenze, csv, terminale));
            utenze.VerificaInvalidazione();
        }

        private static void LeggeBytes(Lettura utenze, byte[] bytes, string codifica, bool terminale = true)
        {
            Asserisce(Configurazione.ProvaInterpretaCodificaCsv(codifica, out Encoding encoding));
            utenze.Tentativo.IniziaLettura();
            using var flusso = new MemoryStream(bytes);
            using var lettore = DecodificaCsv.Apri(flusso, encoding);
            utenze.Righe = TrasformatoreSepi.Leggi(lettore, Separatore, terminale, utenze.Tentativo);
        }

        private static void RifiutaBytes(byte[] bytes, string codifica)
        {
            var utenze = NuovaUtenza();
            Rifiuta(() => LeggeBytes(utenze, bytes, codifica));
            utenze.VerificaInvalidazione();
        }

        private static void AsserisceValore(Lettura utenze, string colonna, object atteso)
        {
            using var righe = utenze.Righe.Apri();
            Asserisce(righe.Read() && Equals(righe[colonna], atteso) && !righe.Read());
        }

        private static void VerificaVirgolette(string denominazione, bool terminale)
        {
            var campi = CreaRecord();
            campi[1] = denominazione;
            string fine = terminale ? ";" : "";
            var utenze = NuovaUtenza();
            Legge(utenze, Header + fine + "\n" + Riga(campi) + fine, terminale);
            AsserisceValore(utenze, "Cognome/Denominazione", denominazione);
        }

        private static void VerificaCodifica(string valore, int codePage)
        {
            Asserisce(Configurazione.ProvaInterpretaCodificaCsv(valore, out Encoding encoding));
            Asserisce(encoding.CodePage == codePage && encoding.DecoderFallback is DecoderExceptionFallback);
        }

        private static void Soglia(string valore, decimal? attesa)
        {
            Asserisce(Configurazione.ProvaInterpretaSogliaCardinalita(valore, out decimal? effettiva));
            Asserisce(effettiva == attesa);
        }

        private static void SogliaNonValida(string valore)
        {
            Asserisce(!Configurazione.ProvaInterpretaSogliaCardinalita(valore, out _));
        }

        private static IEnumerable<(string Nome, Action Esegui)> ProveTipi()
        {
            foreach (var (indice, testo, atteso) in new (int, string, object)[]
            {
                (16, "01-02-2026", new DateTime(2026, 2, 1)),
                (16, "29-02-2024", new DateTime(2024, 2, 29)),
                (16, "31-12-2026", new DateTime(2026, 12, 31)),
                (17, "", DBNull.Value),
                (17, "  ", DBNull.Value),
                (17, "29-02-2024", new DateTime(2024, 2, 29)),
                (17, "01-03-2024", new DateTime(2024, 3, 1)),
                (27, " 0003 ", (short)3),
                (27, "32767", short.MaxValue),
                (27, "32.767", short.MaxValue),
                (29, "0,01", 0.01m),
                (29, "0,50", 0.50m),
                (29, " 1.234,56 ", 1234.56m),
                (29, "12.345.678,9", 12345678.9m),
                (29, "99.999.999,99", 99999999.99m),
                (29, "99999999,99", 99999999.99m),
                (29, "0012", 12m)
            })
                yield return ($"{Intestazione[indice]} tipizzato da '{testo}'", () => Verifica(indice, testo, atteso));

            foreach (int indice in new[] { 27, 29 })
                foreach (string testo in new[] { "", "  ", "0", "0000", "0,00" })
                    yield return ($"{Intestazione[indice]} nullo da '{testo}'", () => Verifica(indice, testo, DBNull.Value));

            foreach (int indice in new[] { 24, 25, 26 }) // Foglio, Numero, Subalterno
                foreach (var (testo, atteso) in new (string, object)[]
                {
                    ("0007", "7"),
                    ("0012A", "12A"),
                    ("12A,00", "12A"),
                    ("  0012A,00  ", "12A"),
                    ("0045/2,00", "45/2"),
                    (" 12  A ", "12  A"),
                    (" 00A  01234,00 ", "A  01234"),
                    ("123456\U0001F600", "123456\U0001F600"),
                    ("", DBNull.Value),
                    ("   ", DBNull.Value),
                    ("0", DBNull.Value),
                    ("0000", DBNull.Value),
                    ("0,00", DBNull.Value),
                    ("0000,00", DBNull.Value)
                })
                    yield return ($"{Intestazione[indice]} catastale da '{testo}'", () => Verifica(indice, testo, atteso));

            foreach (var (ncf, fonte, atteso) in new (string, string, object)[]
            {
                ("", "0001", "1"),
                ("", "0012A", "12A"),
                ("3", "0012,00", "12"),
                ("3", "ANAGRAFE,00", "ANAGRAFE"),
                ("", "  00DA  ANAGRAFE,00  ", "DA  ANAGRAFE"),
                ("3", " Dichiarazione utente ", "Dichiarazione utente"),
                ("3", "", DBNull.Value),
                ("3", "   ", DBNull.Value),
                ("3", "0", DBNull.Value),
                ("", "0000", DBNull.Value),
                ("3", "0,00", DBNull.Value),
                ("3", "0000,00", DBNull.Value),
                ("", " 00" + new string('A', 32) + ",00 ", new string('A', 32)),
                ("3", new string('A', 30) + "\U0001F600", new string('A', 30) + "\U0001F600")
            })
                yield return ($"Fonte aggiornamento NCF da '{fonte}' con NCF '{ncf}'", () =>
                {
                    var campi = CreaRecord();
                    campi[27] = ncf;
                    campi[28] = fonte;
                    var utenze = NuovaUtenza();
                    Legge(utenze, Header + "\n" + Riga(campi));
                    AsserisceValore(utenze, "Fonte aggiornamento NCF", atteso);
                    AsserisceValore(utenze, "NCF", ncf.Length == 0 ? DBNull.Value : (short)3);
                });

            static void Verifica(int indice, string testo, object atteso)
            {
                var campi = CreaRecord();
                campi[indice] = testo;
                var utenze = NuovaUtenza();
                Legge(utenze, Header + "\n" + Riga(campi));
                AsserisceValore(utenze, Intestazione[indice], atteso);
            }

            string[] oltreLimiteCatastale = { " 00AB1234567,00 ", "1234567\U0001F600" };
            foreach (var (indice, errati) in new[]
            {
                (16, new[] { "", " ", "2026-01-31", "20260131", "1-02-2024", "29-02-2023", "31-04-2026",
                    "01-02-2026 10:00", "29/02/2024", "29/02-2024", "29-02/2024", "29.02.2024",
                    " 29-02-2024", "29-02-2024 ", "02-29-2024" }),
                (17, new[] { "28-02-2024", "01-03-24", "31-11-2024", "NULL", "01/03/2024", "01-03/2024",
                    "01/03-2024", "2024-03-01", "01-3-2024", "01-03-2024 ", "29-02-2025" }),
                (24, oltreLimiteCatastale),
                (25, oltreLimiteCatastale),
                (26, oltreLimiteCatastale),
                (27, new[] { "32768", "32.768", "3,00", "1,5", "1.5", "-1", "NULL" }),
                (28, new[] { " 00" + "DATO_RISERVATO".PadRight(33, 'A') + ",00 ", new string('A', 31) + "\U0001F600" }),
                (29, new[] { "100.000.000,00", "0,001", "0.50", ",50", "1,", "-0,01", "12.34,56", "1..000",
                    "1,234.56", "1.000,1,2", "1 000,00", "1e2", "NULL", "DATO_RISERVATO" })
            })
                foreach (string testo in errati)
                    yield return ($"Rifiuto {Intestazione[indice]} '{testo}' dopo una riga valida", () =>
                    {
                        var campi = CreaRecord();
                        campi[indice] = testo;
                        var traccia = new Esecuzione();
                        var utenze = new Lettura(traccia);
                        try
                        {
                            Legge(utenze, Header + "\n" + Riga(CreaRecord()) + "\n" + Riga(campi));
                            throw new Exception("Valore non valido acquisito.");
                        }
                        catch (ErroreProcedura errore)
                        {
                            Asserisce(errore.Message.Contains("riga CSV 3") && errore.Message.Contains(Intestazione[indice])
                                && !errore.Message.Contains("DATO_RISERVATO"));
                        }
                        Asserisce(traccia.Conteggi == "lette=2 validate=1 caricate=0 scartate=1");
                        utenze.VerificaInvalidazione();
                    });
        }

        private static IEnumerable<(string Nome, Action Esegui)> ProveTracciato()
        {
            foreach (bool terminale in new[] { false, true })
            {
                string fine = terminale ? ";\n" : "\n";
                string riga = Riga(CreaRecord());
                foreach (int posizione in new[] { 0, 15, 30 })
                    yield return ($"P1.03 colonna aggiuntiva in posizione {posizione + 1}, terminale {terminale}", () =>
                    {
                        var nomi = Intestazione.ToList();
                        var valori = CreaRecord().ToList();
                        nomi.Insert(posizione, "RISERVATO");
                        valori.Insert(posizione, "VALORE_RISERVATO");
                        Esecuzione traccia = new();
                        Lettura utenze = new(traccia);
                        Legge(utenze, Header + fine + riga + fine, terminale);
                        try
                        {
                            Legge(utenze, Riga(nomi.ToArray()) + fine + Riga(valori.ToArray()) + fine, terminale);
                            throw new Exception("Acquisita una colonna aggiuntiva.");
                        }
                        catch (ErroreProcedura e)
                        {
                            Asserisce(e.Message.Contains("attese 30 colonne, trovate 31") &&
                                !e.Message.Contains("RISERVATO") && traccia.Lette == 0 && traccia.Validate == 0);
                        }
                        utenze.VerificaInvalidazione();
                    });

                yield return ($"P1.03 intestazione sostituita a parità di colonne, terminale {terminale}", () =>
                    RifiutaCsv(Header.Replace("Codice soggetto", "Sostituzione") + fine + riga + fine, terminale));
                yield return ($"P1.03 colonne riordinate e spazi nei nomi, terminale {terminale}", () =>
                {
                    var utenze = NuovaUtenza();
                    var nomi = Intestazione.Reverse().Select(n => " " + n.ToUpperInvariant() + " ").ToArray();
                    Legge(utenze, Riga(nomi) + fine + Riga(CreaRecord().Reverse().ToArray()) + fine, terminale);
                    AsserisceValore(utenze, "Codice soggetto", "00000001");
                    AsserisceValore(utenze, "Data inizio occupazione", new DateTime(2024, 2, 29));
                });
            }

            foreach (string codifica in new[] { "windows-1252", "utf-8" })
                yield return ($"P1.03 testo letterale e spazi preservati in {codifica}", () =>
                {
                    const string valore = "\t\"Città d’Oro ' ^*+_:\u00A0";
                    var utenze = NuovaUtenza();
                    string csv = Header + ";\n" + Riga(CreaRecord(valore)) + ";";
                    LeggeBytes(utenze, Encoding.GetEncoding(codifica).GetBytes(csv), codifica);
                    AsserisceValore(utenze, "Nome", valore);
                });

            yield return ("P1.03 UTF-8 senza BOM compatibile anche con Windows-1252, nessuna autodetezione", () =>
            {
                var utenze = NuovaUtenza();
                byte[] csv = Encoding.UTF8.GetBytes(Header + ";\n" + Riga(CreaRecord("Città")) + ";");
                LeggeBytes(utenze, csv, "windows-1252");
                AsserisceValore(utenze, "Nome", Encoding.GetEncoding(1252).GetString(Encoding.UTF8.GetBytes("Città")));
            });

            byte[] valido = Encoding.UTF8.GetBytes(Header + ";\n" + Riga(CreaRecord()) + ";\n");
            foreach (string carattere in new[] { "à", "€", "\U0001F600" })
            {
                byte[] bytes = Encoding.UTF8.GetBytes(carattere);
                foreach (int n in Enumerable.Range(1, bytes.Length - 1))
                    yield return ($"P1.03 UTF-8 incompleto a fine file, {n} byte su {bytes.Length}", () =>
                        RifiutaBytes(valido.Concat(bytes.Take(n)).ToArray(), "utf-8"));

                yield return ($"P1.03 UTF-8 valido in ultima posizione, {bytes.Length} byte", () =>
                {
                    var utenze = NuovaUtenza();
                    // Sposta Nome in ultima posizione per lasciare il carattere alla fine del flusso.
                    string UltimoNome(string[] campi) =>
                        Riga(campi.Where((_, i) => i != 2).Concat(new[] { campi[2] }).ToArray());
                    string csv = UltimoNome(Intestazione) + "\n" + UltimoNome(CreaRecord(carattere));
                    LeggeBytes(utenze, Encoding.UTF8.GetBytes(csv), "utf-8", terminale: false);
                    AsserisceValore(utenze, "Nome", carattere);
                });
            }
        }

        private static int Main()
        {
            string record = Riga(CreaRecord());
            string csvValido = Header + "\n" + record;
            string csvTerminale = Header + ";\n" + record + ";";
            const string nomeUnicode = "CITTÀ D’INGEGNO";
            string csvUnicode = Header + ";\n" + Riga(CreaRecord(nomeUnicode)) + ";";
            byte[] cp1252 = Encoding.GetEncoding(1252).GetBytes(csvUnicode);
            byte[] utf8 = Encoding.UTF8.GetBytes(csvUnicode);
            byte[] utf8Bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(utf8).ToArray();
            var tests = new (string Nome, Action Esegui)[]
            {
                ("Conteggi senza intestazione e righe bianche", () =>
                {
                    Esecuzione traccia = new();
                    Lettura utenze = new(traccia);
                    Legge(utenze, Header + "\n\n  \n" + Riga(CreaRecord()) + "\n" + Riga(CreaRecord()));
                    Asserisce(traccia.Conteggi == "lette=2 validate=2 caricate=0 scartate=0");
                }),
                ("Primo scarto, contatori conservati e dati invalidati", () =>
                {
                    Esecuzione traccia = new();
                    Lettura utenze = new(traccia);
                    Rifiuta(() => Legge(utenze, Header + "\n" + Riga(CreaRecord()) + "\nerrata\n" + Riga(CreaRecord())));
                    Asserisce(traccia.Conteggi == "lette=2 validate=1 caricate=0 scartate=1");
                    utenze.VerificaInvalidazione();
                }),
                ("BOM rifiutato dopo lettura valida, contatori azzerati", () =>
                {
                    Esecuzione traccia = new();
                    Lettura utenze = new(traccia);
                    Legge(utenze, Header + "\n" + Riga(CreaRecord()));
                    Rifiuta(() => LeggeBytes(utenze, utf8Bom, "windows-1252"));
                    Asserisce(traccia.Conteggi == "lette=0 validate=0 caricate=0 scartate=0");
                }),
                ("File vuoto", () => RifiutaCsv("")),
                ("File di sole righe vuote", () => RifiutaCsv("\n  \n")),
                ("Sola intestazione", () => RifiutaCsv(Header)),
                ("Intestazione e righe vuote", () => RifiutaCsv(Header + "\n\n  \n")),
                ("Intestazione mancante di una colonna", () => RifiutaCsv(Riga(Intestazione.Take(29).ToArray()) + "\n" + record)),
                ("Intestazione duplicata senza distinzione di maiuscole", () => RifiutaCsv(Header + ";nome\n" + record + ";X")),
                ("Intestazione con nome vuoto", () => RifiutaCsv(Header + ";\n" + record + ";X")),
                ("Record con campi insufficienti", () => RifiutaCsv(Header + "\n" + Riga(CreaRecord().Take(29).ToArray()))),
                ("Record con campi in eccesso", () => RifiutaCsv(csvValido + ";X")),
                ("Record di soli separatori", () => RifiutaCsv(Header + "\n" + new string(Separatore, 29))),
                ("Record vuoto dopo un record valido", () => RifiutaCsv(csvValido + "\n" + new string(Separatore, 29))),
                ("Record con sole virgolette letterali", () => RifiutaCsv(Header + "\n" + Riga(Enumerable.Repeat("\"\"", 30).ToArray()))),
                ("Virgolette letterali conservate senza terminatore", () => VerificaVirgolette("\"SINTETICO\"", false)),
                ("Intestazione con campo aggiuntivo e record altrimenti vuoto", () => RifiutaCsv(Header + ";Extra\n" + new string(Separatore, 30) + "X")),
                ("Record privo di valori utili dopo normalizzazione", () =>
                {
                    var campi = Enumerable.Repeat(string.Empty, 30).ToArray();
                    campi[24] = "0000";
                    RifiutaCsv(Header + "\n" + Riga(campi));
                }),
                ("Campo troppo lungo", () => RifiutaCsv(Header + "\n" + Riga(CreaRecord(new string('A', 65))))),
                ("Lunghezza massima ammessa", () => Legge(NuovaUtenza(), Header + "\n" + Riga(CreaRecord(new string('A', 64))))),
                ("Unicode supplementare al limite UTF-16", () => Legge(NuovaUtenza(), Header + "\n" + Riga(CreaRecord(string.Concat(Enumerable.Repeat("\U0001F600", 32)))))),
                ("Unicode supplementare oltre limite UTF-16", () => RifiutaCsv(Header + "\n" + Riga(CreaRecord(string.Concat(Enumerable.Repeat("\U0001F600", 33)))))),
                ("CSV valido", () => Legge(NuovaUtenza(), csvValido)),
                ("Colonne riordinate", () => Legge(NuovaUtenza(), Riga(Intestazione.Reverse().ToArray()) + "\n" + Riga(CreaRecord().Reverse().ToArray()))),
                ("Colonna aggiuntiva rifiutata", () => RifiutaCsv(Header + ";Extra\n" + record + ";X")),
                ("Righe fisicamente vuote ignorate", () => Legge(NuovaUtenza(), Header + "\n\n   \n" + record + "\n\n")),
                ("Fallimento dopo acquisizione precedente", () =>
                {
                    var utenze = NuovaUtenza();
                    Legge(utenze, csvValido);
                    Rifiuta(() => Legge(utenze, Header));
                    utenze.VerificaInvalidazione();
                }),
                ("Tracciato SEPi con separatore terminale e campo finale vuoto", () =>
                {
                    var utenze = NuovaUtenza();
                    Legge(utenze, csvTerminale, true);
                    AsserisceValore(utenze, "Codice soggetto", "00000001");
                    AsserisceValore(utenze, "Superficie", DBNull.Value);
                }),
                ("Separatore terminale con superficie valorizzata", () =>
                {
                    var campi = CreaRecord();
                    campi[29] = "123,00";
                    var utenze = NuovaUtenza();
                    Legge(utenze, Header + ";\n" + Riga(campi) + ";", true);
                    AsserisceValore(utenze, "Superficie", 123m);
                }),
                ("Intestazione senza terminatore obbligatorio", () => RifiutaCsv(Header + "\n" + record + ";", true)),
                ("Record senza terminatore obbligatorio", () =>
                {
                    var campi = CreaRecord();
                    campi[29] = "123";
                    RifiutaCsv(Header + ";\n" + Riga(campi), true);
                }),
                ("Record senza terminatore con ultimo campo vuoto", () => RifiutaCsv(Header + ";\n" + record, true)),
                ("Terminatore aggiuntivo nell'intestazione", () => RifiutaCsv(Header + ";;\n" + record + ";", true)),
                ("Terminatore aggiuntivo nel record", () => RifiutaCsv(csvTerminale + ";", true)),
                ("Terminatore disabilitato ma presente", () => RifiutaCsv(csvTerminale)),
                ("Sola intestazione con terminatore", () => RifiutaCsv(Header + ";", true)),
                ("Record privo di valori con terminatore", () => RifiutaCsv(Header + ";\n" + new string(Separatore, 30), true)),
                ("Record di sole virgolette con terminatore", () => RifiutaCsv(Header + ";\n" + Riga(Enumerable.Repeat("\"\"", 30).ToArray()) + ";", true)),
                ("Virgolette letterali con terminatore", () => VerificaVirgolette("DITTA \"SINTETICA\"", true)),
                ("Virgolette iniziali non bilanciate", () => VerificaVirgolette("\"DITTA SINTETICA", true)),
                ("Separatore all'interno di virgolette non supportato", () => RifiutaCsv(Header + ";\n" + Riga(CreaRecord("\"SINT;ETICO\"")) + ";", true)),
                ("Codifica Windows-1252 esplicita", () => VerificaCodifica("windows-1252", 1252)),
                ("Codifica UTF-8 esplicita", () => VerificaCodifica("utf-8", 65001)),
                ("Codifica mancante", () => Asserisce(!Configurazione.ProvaInterpretaCodificaCsv(null, out _))),
                ("Codifica vuota", () => Asserisce(!Configurazione.ProvaInterpretaCodificaCsv("", out _))),
                ("Codifica non supportata", () => Asserisce(!Configurazione.ProvaInterpretaCodificaCsv("utf-16", out _))),
                ("Byte Windows-1252 conservati", () =>
                {
                    var utenze = NuovaUtenza();
                    LeggeBytes(utenze, cp1252, "windows-1252");
                    AsserisceValore(utenze, "Nome", nomeUnicode);
                }),
                ("UTF-8 senza BOM", () =>
                {
                    var utenze = NuovaUtenza();
                    LeggeBytes(utenze, utf8, "utf-8");
                    AsserisceValore(utenze, "Nome", nomeUnicode);
                }),
                ("UTF-8 con BOM", () =>
                {
                    var utenze = NuovaUtenza();
                    LeggeBytes(utenze, utf8Bom, "utf-8");
                    AsserisceValore(utenze, "Nome", nomeUnicode);
                }),
                ("BOM UTF-8 incompatibile con Windows-1252", () => RifiutaBytes(utf8Bom, "windows-1252")),
                ("BOM UTF-16 incompatibile", () => RifiutaBytes(new byte[] { 0xFF, 0xFE }.Concat(utf8).ToArray(), "utf-8")),
                ("BOM UTF-32 incompatibile", () => RifiutaBytes(new byte[] { 0x00, 0x00, 0xFE, 0xFF }.Concat(cp1252).ToArray(), "windows-1252")),
                ("Byte Windows-1252 non validi in UTF-8", () => RifiutaBytes(cp1252, "utf-8")),
                ("Errore di decodifica invalida acquisizione precedente", () =>
                {
                    var utenze = NuovaUtenza();
                    LeggeBytes(utenze, utf8, "utf-8");
                    Rifiuta(() => LeggeBytes(utenze, cp1252, "utf-8"));
                    utenze.VerificaInvalidazione();
                }),
                ("Sovrascrittura senza acquisizione", () =>
                {
                    using var sessione = new PubblicatoreSql(null, null, new Esecuzione());
                    Rifiuta(() => sessione.Pubblica(null));
                }),
                ("Riduzione esattamente alla soglia", () => RegolePubblicazione.VerificaRiduzioneCardinalita(90, 100, 10m)),
                ("Riduzione oltre soglia", () => Rifiuta(() => RegolePubblicazione.VerificaRiduzioneCardinalita(89, 100, 10m))),
                ("Cardinalità aumentata", () => RegolePubblicazione.VerificaRiduzioneCardinalita(110, 100, 0m)),
                ("Cardinalità invariata", () => RegolePubblicazione.VerificaRiduzioneCardinalita(100, 100, 0m)),
                ("Cardinalità corrente zero", () => Rifiuta(() => RegolePubblicazione.VerificaRiduzioneCardinalita(0, 100, 100m))),
                ("Cardinalità precedente zero", () => Rifiuta(() => RegolePubblicazione.VerificaRiduzioneCardinalita(1, 0, 100m))),
                ("Soglia assente", () => Soglia(null, null)),
                ("Soglia vuota", () => Soglia("", null)),
                ("Soglia 0", () => Soglia("0", 0m)),
                ("Soglia 100", () => Soglia("100", 100m)),
                ("Soglia decimale", () => Soglia("12.5", 12.5m)),
                ("Soglia negativa", () => SogliaNonValida("-1")),
                ("Soglia oltre 100", () => SogliaNonValida("100.01")),
                ("Soglia con virgola", () => SogliaNonValida("12,5")),
                ("Soglia non numerica", () => SogliaNonValida("abc"))
            }.Concat(ProveTipi()).Concat(ProveTracciato()).ToArray();

            int errori = 0;
            foreach (var test in tests)
            {
                try
                {
                    test.Esegui();
                    Console.WriteLine("[PASS] " + test.Nome);
                }
                catch (Exception eccezione)
                {
                    errori++;
                    Console.Error.WriteLine("[FAIL] " + test.Nome + ": " + eccezione.Message);
                }
            }

            Console.WriteLine($"Test: {tests.Length}, superati: {tests.Length - errori}, falliti: {errori}");
            return errori == 0 ? 0 : 1;
        }
    }
}
