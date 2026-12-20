using System;    // Namespace per la gestione delle eccezioni
using System.IO; // Namespace per la gestione dei file
using System.Threading;

//
namespace ETL.TariUtentiSepi.Classi
{
    /// <summary>
    /// Classe per la gestione del log.
    /// </summary>
    internal sealed class Log : IEventiEsecuzione
    {
        // Definisce le costanti
        public const string USO = "Usa: ETL.TariUtentiSepi.exe -a [-p] | -?";
        private const string HELP =
$@"Importa i dati delle utenze Tari trasmesse da SEPi.
{USO}
  -a   Aggiorna la base dati
  -p   Indica un aggiornamento pianificato
  -?   Visualizza questa guida";

        private const string INTESTAZIONE =
$@"++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++
++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++
++                                                                  ++
++                          Comune di Pisa                          ++
++                         Ufficio Ambiente                         ++
++                                                                  ++
++                     Importazione Utenze Tari                     ++
++                              v.1.1                               ++
++                                                                  ++
++                 Copyright © 2026 - Andrea Sbrana                 ++
++                                                                  ++
++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++
++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++";     // intestazione
        public const string OPERAZIONE_PIANIFICATA = "P";                    // carattere identificativo operazione pianificata
        public const string OPERAZIONE_NON_PIANIFICATA = " ";                // carattere identificativo operazione non pianificata
        public static readonly string RIGA_DIVISORIA = new('+', 70);         // riga divisoria
        public static readonly string RITORNO_A_CAPO = Environment.NewLine;  // ritorno a capo

        private readonly string _indicatoreLancio;
        private string _nomeFile;
        private Esecuzione Esecuzione { get; }

        public Log(bool pianificato, Esecuzione esecuzione)
        {
            Esecuzione = esecuzione;
            _indicatoreLancio = pianificato ? OPERAZIONE_PIANIFICATA : OPERAZIONE_NON_PIANIFICATA;
        }

        public static void VisualizzaIntestazione() => Console.WriteLine(INTESTAZIONE);

        public static void VisualizzaHelp() => Console.WriteLine(HELP);

        public void Avvia(string nomeFile)
        {
            Esecuzione.Fase = Fase.Log;
            _nomeFile = nomeFile;
            string riga = Formatta("AVVIO PROCEDURA");
            ScriveFile(riga, avvio: true);
            Console.Write(riga);
        }

        public void Registra(string messaggio)
        {
            Esecuzione.Fase = Fase.Log;
            string riga = Formatta(messaggio);
            ScriveFile(riga);
            Console.Write(riga);
        }

        public void Conclude(string messaggio)
        {
            Esecuzione.Fase = Fase.Log;
            string righe = Formatta($"{messaggio} - codice=0 {Esecuzione.Conteggi}") + RIGA_DIVISORIA + RITORNO_A_CAPO;
            ScriveFile(righe);
            // Il log contiene già l'esito definitivo. Un canale stdout chiuso non lo deve duplicare.
            try { Console.Write(righe); }
            catch (IOException) { Console.Error.Write(righe); }
        }

        public void SegnalaFallimento(string dettaglio, string categoria, Recupero recupero)
        {
            string istruzioni = recupero switch
            {
                Recupero.NonRipetere => "non ripetere il lotto",
                Recupero.Verificare => "sospendere i rilanci e verificare manualmente registro e UTENTI",
                Recupero.Riprovare => "riprovare lo stesso lotto dopo la rimozione della causa",
                _ => "correggere la causa prima del rilancio"
            };
            string Riepilogo() => Formatta($"FALLIMENTO PROCEDURA - {dettaglio}{Esecuzione.ErroriSecondari}" +
                $" - recupero={recupero} ({istruzioni}) - codice=1 categoria={categoria} {Esecuzione.Conteggi}") +
                RIGA_DIVISORIA + RITORNO_A_CAPO;

            string righe = Riepilogo();
            // Se è fallita la scrittura, non ripeterla. Il file potrebbe aver ricevuto parte dell'esito.
            if (_nomeFile != null)
            {
                try
                {
                    ScriveFile(righe);
                }
                catch (ErroreProcedura errore)
                {
                    Esecuzione.Annota("Log", errore);
                    righe = Riepilogo();
                }
            }
            Console.Error.Write(righe);
        }

        private string Formatta(string messaggio) =>
            $"{DateTime.Now:dd/MM/yyyy HH:mm:ss} |{_indicatoreLancio}| {Esecuzione.Contesto} {messaggio}{RITORNO_A_CAPO}";

        private FileStream ApreInAppend()
        {
            // Su Windows un altro processo può avere il log aperto per una singola riga.
            // Riprovare solo l'apertura, mai una scrittura che potrebbe essere già avvenuta.
            for (int tentativo = 0; ; tentativo++)
            {
                try
                {
                    return new FileStream(_nomeFile, FileMode.Append, FileAccess.Write, FileShare.Read);
                }
                catch (IOException errore) when (tentativo < 20 && (errore.HResult & 0xFFFF) is 32 or 33)
                {
                    Thread.Sleep(25);
                }
            }
        }

        private void ScriveFile(string testo, bool avvio = false)
        {
            try
            {
                using FileStream file = ApreInAppend();
                using StreamWriter log = new(file);
                if (avvio && file.Length == 0)
                    log.WriteLine(INTESTAZIONE);
                log.Write(testo);
            }
            catch (Exception causa)
            {
                _nomeFile = null;
                throw new ErroreProcedura("scrittura del file di log non riuscita", causa);
            }
        }
    }
}
