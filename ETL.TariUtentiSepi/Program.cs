using System;
using System.Text;
using ETL.TariUtentiSepi.Classi;

namespace it.pisa.comune.ambiente.sepi.ImportazioneUtenzeTari
{
    internal static class Program
    {
        private const int SUCCESSO = 0;
        private const int FALLIMENTO = 1;

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            return Esegue(args, (c, e) => new PubblicatoreSql(c.Accesso, c.RiduzioneMassimaCardinalitaPercentuale, e));
        }

        internal static int Esegue(string[] args, Func<IConfigurazione, Esecuzione, ISessionePubblicazione> creaSessione,
            string fileConfigurazione = null, Func<IOpzioniSorgente, Esecuzione, ISorgenteSepi> creaSorgente = null,
            Action<string> salvaScheda = null)
        {
            Log.VisualizzaIntestazione();
            string argomenti = string.Join(" ", args).Trim();
            if (argomenti == "-?")
            {
                Log.VisualizzaHelp();
                return SUCCESSO;
            }

            Esecuzione esecuzione = new();
            Log log = new(argomenti == "-a -p", esecuzione);
            if (argomenti != "-a" && argomenti != "-a -p")
            {
                log.SegnalaFallimento(argomenti.Length == 0 ? "Parametri non inseriti." : "Parametri non corretti.",
                    nameof(Fase.Argomenti), Recupero.Correggere);
                Console.Error.WriteLine(Log.USO);
                return FALLIMENTO;
            }

            RegistroEsecuzioni registro = new(esecuzione, argomenti == "-a -p", fileConfigurazione);
            EsitoImportazione? esito = null;
            string lotto = null;
            try
            {
                esecuzione.Fase = Fase.Configurazione;
                Configurazione configurazione = new(fileConfigurazione);
                if (!configurazione.VerificaFile())
                    throw new ErroreProcedura("File di configurazione non trovato.");
                if (!configurazione.Legge(out string errore))
                    throw new ErroreProcedura(errore ?? "Configurazione non valida.");

                log.Avvia(configurazione.NomeFileLog);
                int cardinalita;
                log.Registra("verifica database");
                esecuzione.Fase = Fase.Connessione;
                ISessionePubblicazione sessione = creaSessione(configurazione, esecuzione);
                try
                {
                    sessione.Apri();
                    registro.Avvia(salvaScheda ?? new RegistroSql(configurazione.Accesso).Salva);
                    log.Registra("database disponibile");
                    var sorgente = creaSorgente == null
                        ? new SorgenteSepi(configurazione, esecuzione)
                        : creaSorgente(configurazione, esecuzione);
                    ImportaUltimoLotto importazione = new(sessione, sorgente, log, esecuzione, registro.Avanzamento);
                    (esito, lotto, cardinalita) = importazione.Esegui(
                        configurazione.SeparatoreCsv[0], configurazione.SeparatoreTerminaleCsv);
                    esecuzione.Caricate = cardinalita;
                    esecuzione.RecuperoLotto = Recupero.NonRipetere;
                }
                finally
                {
                    esecuzione.Rilascia(sessione, "RilascioDatabase", erroreInCorso: !esito.HasValue);
                }

                // Segnalare il completamento solo dopo il rilascio del database.
                registro.Concludi(esito.Value);
                if (esito == EsitoImportazione.Importato)
                    log.Registra($"FINE AGGIORNAMENTO - {lotto} - righe riconciliate={cardinalita}");

                string messaggio = esito switch
                {
                    EsitoImportazione.Importato => "aggiornamento importato",
                    EsitoImportazione.GiaAcquisito => "lotto già acquisito, nessuna modifica",
                    _ => throw new ErroreProcedura("esito importazione sconosciuto")
                };
                log.Conclude($"CONCLUSIONE PROCEDURA - {messaggio} - {lotto}");
                return SUCCESSO;
            }
            catch (Exception eccezione)
            {
                string dettaglio = ErroreProcedura.Descrive(eccezione);
                if (esecuzione.Caricate > 0 && esecuzione.Fase != Fase.Commit)
                    dettaglio = $"commit già confermato per il lotto {esecuzione.Lotto} - {dettaglio}";
                else if (esito == EsitoImportazione.GiaAcquisito)
                    dettaglio = $"lotto già acquisito, nessuna modifica - {dettaglio}";

                string categoria = esecuzione.Categoria(eccezione);
                Recupero recupero = esecuzione.DecideRecupero(eccezione);
                dettaglio += registro.Fallimento(esito, categoria, recupero);
                log.SegnalaFallimento(dettaglio, categoria, recupero);
                return FALLIMENTO;
            }
        }
    }
}
