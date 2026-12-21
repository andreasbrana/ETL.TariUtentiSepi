using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ETL.TariUtentiSepi.Tests
{
    internal static partial class Program
    {
        private static IEnumerable<(string Nome, Action<Prova> Esegue)> ProveRegistro()
        {
            const string lettura = "connessione registro-" + Ultimo + " utenze-" + Ultimo + " lettura";
            const string scrittura = lettura + " scrittura rilascio";
            static void Verifica(string json, params string[] requisiti)
            {
                VerificaCondizione(!json.Contains(Riservato) && !json.Contains("test_") && !json.Contains(".csv") &&
                    requisiti.All(json.Contains), "scheda tecnica non conforme");
            }
            static string Locale(Prova p)
            {
                string cartella = Path.Combine(Path.GetDirectoryName(p.Ini), "EsecuzioniDaRecuperare");
                string id = VerificaTraccia(p.Output).ToString("D");
                string testo = File.ReadAllText(Path.Combine(cartella, id + ".json"));
                VerificaCondizione(Directory.GetFiles(cartella).Length == 1, "appoggio duplicato o incompleto");
                Verifica(testo, id, "\"codice\":1", "\"fine_utc\":\"");
                return testo;
            }
            yield return ("P2.04 - Traccia pianificata prima e dopo la pubblicazione", p =>
            {
                p.CreaLotti();
                p.Db.Scrittura = () =>
                {
                    VerificaCondizione(p.Schede.Count == 3, "registro tardivo");
                    Verifica(p.Schede[0], "\"lotto\":null", "Connessione");
                    Verifica(p.Schede[1], Ultimo, "Registro");
                    Verifica(p.Schede[2], "Caricamento", "\"validate\":3", "\"codice\":null", "\"caricate\":null");
                };
                p.Verifica(0, scrittura, "aggiornamento importato", "-a -p");
                foreach (string scheda in p.Schede)
                    Verifica(scheda, "Pianificata", VerificaTraccia(p.Output).ToString("D"));
                Verifica(p.Schede.Single(x => x.Contains("\"codice\":0")), "Confermata", "NonRipetere");
            });
            yield return ("P2.04 - INI assente, esito locale senza dati riservati", p =>
            {
                File.Delete(p.Ini);
                p.Verifica(1, "", "esito locale", logAtteso: false);
                Verifica(Locale(p), "Manuale", "Configurazione", "Correggere", "NonPubblicata", "\"lotto\":null");
            });
            yield return ("P2.04 - SQL indisponibile, nessun secondo accesso", p =>
            {
                p.Db.Disponibile = false;
                p.Verifica(1, "connessione rilascio", "database non disponibile");
                VerificaCondizione(!p.Schede.Any(), "scrittura prima della verifica del database");
                Verifica(Locale(p), "Connessione", "NonPubblicata");
            });
            yield return ("P2.04 - Registro indisponibile dopo la validazione", p =>
            {
                p.CreaLotti();
                p.Registrazione = s => { if (s.Contains("Caricamento")) throw new IOException(Riservato); };
                p.Verifica(1, lettura + " rilascio", "categoria=RegistroEsecuzioni");
                Verifica(Locale(p), "\"validate\":3", "\"caricate\":0", "NonPubblicata", Ultimo);
            });
            yield return ("P2.04 - Registro indisponibile dopo il commit", p =>
            {
                p.CreaLotti();
                p.Registrazione = s => { if (s.Contains("\"codice\":0")) throw new IOException(Riservato); };
                p.Verifica(1, scrittura, "commit già confermato");
                Verifica(Locale(p), "RegistroEsecuzioni", "\"caricate\":3", "Confermata", "NonRipetere");
            });
            yield return ("P2.04 - Guasto del registro dopo la verifica di un duplicato", p =>
            {
                p.CreaLotti();
                p.Db.Acquisito = true;
                p.Registrazione = s => { if (s.Contains("GiaAcquisito")) throw new IOException(Riservato); };
                p.Verifica(1, "connessione registro-" + Ultimo + " rilascio", "non ripetere il lotto");
                Verifica(Locale(p), "GiaAcquisito", "\"caricate\":0", "NonRipetere");
            });
            yield return ("P2.04 - Incerto e chiusura SQL fallita, conservare la causa", p =>
            {
                p.CreaLotti();
                p.Db.Scrittura = () => { p.Db.Tentativo.Caricate = null; throw new IOException(Riservato); };
                p.Registrazione = s => { if (s.Contains("Incerta")) throw new IOException(Riservato); };
                p.Verifica(1, scrittura, "secondario=RegistroEsecuzioni");
                Verifica(Locale(p), "Caricamento", "\"caricate\":null", "Incerta", "Verificare");
            });
            yield return ("P2.04 - Nessun supporto disponibile, segnalazione su stderr", p =>
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(p.Ini), "EsecuzioniDaRecuperare"), "");
                p.Registrazione = s => throw new IOException(Riservato);
                p.Verifica(1, "connessione rilascio", "secondario=AppoggioLocale");
            });
            yield return ("P2.04 - Errore di log alla conclusione di un duplicato", p =>
            {
                p.CreaLotti();
                p.Db.Acquisito = true;
                p.Db.Rilascio = p.BloccaLog;
                p.Verifica(1, "connessione registro-" + Ultimo + " rilascio", "categoria=Log", logAtteso: false);
                Verifica(p.Schede.Last(), "GiaAcquisito", "\"codice\":1", "Log", "NonRipetere");
            });
        }
    }
}
