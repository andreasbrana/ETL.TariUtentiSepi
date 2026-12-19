using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private const string Riservato = "DATO_SINTETICO_RISERVATO";

        private void VerificaRiservatezza(string testo)
        {
            if (testo.Contains(_db.Password) || testo.Contains(_db.Utente) || testo.Contains(_cartella) ||
                (_nuovaPassword != null && testo.Contains(_nuovaPassword)) ||
                (_profilo != null && _profilo.ContieneCredenziali(testo)) ||
                testo.IndexOf(".dpapi", StringComparison.OrdinalIgnoreCase) >= 0 || testo.Contains(Riservato) || testo.Contains("0012,00"))
                throw new InvalidDataException("Dati del CSV o della configurazione nella diagnostica.");
        }

        private static Guid IdEsecuzione(string testo)
        {
            var eventi = testo.Split('\n').Where(r => r.Contains("|P|") || r.Contains("| |")).ToArray();
            Guid? id = null;
            long durata = 0;
            foreach (string riga in eventi)
            {
                var match = Regex.Match(riga, @"\|[ P]\| esecuzione=([0-9a-f-]{36}) durata_ms=(\d+) ");
                if (!Guid.TryParseExact(match.Groups[1].Value, "D", out Guid corrente) || corrente == Guid.Empty ||
                    (id.HasValue && id != corrente) || !long.TryParse(match.Groups[2].Value, out long ms) || ms < durata)
                    throw new InvalidDataException("GUID o tempo di esecuzione incoerente.");
                id = corrente;
                durata = ms;
            }
            return id ?? throw new InvalidDataException("Traccia mancante.");
        }

        private static Guid VerificaTraccia(string log, string console, int codice)
        {
            VerificaEsito(log, codice);
            Guid id = IdEsecuzione(console);
            string finale = UltimoEvento(log);
            if (IdEsecuzione(log) != id || Regex.Matches(log, "AVVIO PROCEDURA").Count != 1 ||
                !finale.Contains($"esecuzione={id:D}") || !finale.Contains("codice=" + codice) ||
                finale.Contains("categoria=") != (codice == 1) ||
                !Regex.IsMatch(finale, @"lette=\d+ validate=\d+ caricate=(?:\d+|incerto) scartate=\d+$"))
                throw new InvalidDataException("Traccia incompleta o incoerente fra log e console.");
            return id;
        }

        private void VerificaPubblicazione(string log, string lotto, int righe)
        {
            Guid registrato = (Guid)_db.Valore($"SELECT id_esecuzione FROM {RegistroSql} WHERE aggiornamento = '{lotto}'");
            string finale = UltimoEvento(log);
            if (IdEsecuzione(log) != registrato || !finale.Contains($"lotto={lotto} file=test_{lotto}_sepi.csv") ||
                !finale.Contains($"lette={righe} validate={righe} caricate={righe} scartate=0"))
                throw new InvalidDataException("Lotto, contatori o identificativo non corrispondenti al registro SQL.");
        }

        private static string EventiDi(string log, Guid id) =>
            string.Join("\n", log.Split('\n').Where(r => r.Contains($"esecuzione={id:D} ")));

        // Il primo caricamento ha appena pubblicato 20261201. Il log resta aperto agli accodamenti.
        private void VerificaP007()
        {
            string utenti = _db.Utenti(), registro = _db.Registro();
            string iniziale = LeggeLog();
            var replica = EsegueProcesso();
            string log = LeggeLog();
            Guid id = IdEsecuzione(replica.Testo);
            string eventi = EventiDi(log, id);
            VerificaTraccia(eventi, replica.Testo, 0);
            if (replica.Codice != 0 || !log.StartsWith(iniziale, StringComparison.Ordinal) ||
                id == IdEsecuzione(iniziale) || !eventi.Contains("lotto già acquisito") ||
                !eventi.Contains("lette=0 validate=0 caricate=0 scartate=0") ||
                _db.Utenti() != utenti || _db.Registro() != registro)
                throw new InvalidDataException("Duplicato attribuito al primo caricamento o dati alterati.");
            Superato("Rilancio sullo stesso log con GUID distinto e registro invariato", 0);

            string ini = File.ReadAllText(Ini);
            try
            {
                File.WriteAllText(Ini, ini.Replace("prefisso=test_", "prefisso=" + Riservato));
                Consegna(Path.Combine(_cartella, Riservato + "20261202_sepi.csv"), "20261202",
                    Csv("B", 2) + "\n" + Riservato + ";\n");
                var errore = EsegueProcesso();
                string traccia = EventiDi(LeggeLog(), IdEsecuzione(errore.Testo));
                VerificaTraccia(traccia, errore.Testo, 1);
                if (errore.Codice != 1 || !traccia.Contains("lotto=20261202 file_sha256=") ||
                    !traccia.Contains("categoria=Validazione lette=3 validate=2 caricate=0 scartate=1") ||
                    _db.Utenti() != utenti || _db.Registro() != registro)
                    throw new InvalidDataException("Riepilogo dello scarto o invarianza delle tabelle errati.");
                Superato("Scarto dopo due righe valide e riservatezza del nome e del contenuto", 1);
            }
            finally
            {
                File.WriteAllText(Ini, ini);
            }
        }
    }
}
