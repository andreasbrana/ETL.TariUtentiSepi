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
            return Esegue(args, () => new Database(), (database, lotto, esecuzione) => new Utenze(database, lotto, esecuzione));
        }

        internal static int Esegue(string[] args, Func<IDatabase> creaDatabase,
            Func<IDatabase, string, Esecuzione, IUtenze> creaUtenze, string fileConfigurazione = null)
        {
            Log.VisualizzaIntestazione();
            string argomenti = string.Join(" ", args).Trim();
            if (argomenti == "-?")
            {
                Log.VisualizzaHelp();
                return SUCCESSO;
            }

            Log log = new(argomenti == "-a -p");
            Esecuzione esecuzione = log.Esecuzione;
            if (argomenti != "-a" && argomenti != "-a -p")
            {
                log.SegnalaFallimento(argomenti.Length == 0 ? "Parametri non inseriti." : "Parametri non corretti.",
                    nameof(Fase.Argomenti), Recupero.Correggere);
                Console.Error.WriteLine(Log.USO);
                return FALLIMENTO;
            }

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
                IDatabase database = creaDatabase();
                try
                {
                    database.Configurazione = configurazione;
                    if (!database.Connette(out errore))
                        throw new ErroreProcedura(errore);

                    log.Registra("database disponibile");
                    Aggiornamenti aggiornamenti = new(database, log, creaUtenze);
                    (esito, lotto, cardinalita) = aggiornamenti.Importa();
                    esecuzione.Caricate = cardinalita;
                    esecuzione.RecuperoLotto = Recupero.NonRipetere;
                }
                finally
                {
                    esecuzione.Rilascia(database, "RilascioDatabase", erroreInCorso: !esito.HasValue);
                }

                // Segnalare il completamento solo dopo il rilascio del database.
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

                log.SegnalaFallimento(dettaglio, esecuzione.Categoria(eccezione), esecuzione.DecideRecupero(eccezione));
                return FALLIMENTO;
            }
        }
    }
}
