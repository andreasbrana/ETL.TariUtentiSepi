using System.Text;

namespace ETL.TariUtentiSepi.Classi
{
    internal interface IOpzioniSorgente
    {
        /// <summary>
        /// Percorso contenente i file di aggiornamento.
        /// </summary>
        string PercorsoFilesAggiornamento { get; }

        /// <summary>
        /// Prefisso dei file di aggiornamento.
        /// </summary>
        string PrefissoFilesAggiornamento { get; }

        /// <summary>
        /// Suffisso dei file di aggiornamento.
        /// </summary>
        string SuffissoFilesAggiornamento { get; }

        /// <summary>
        /// Estensione dei file di aggiornamento.
        /// </summary>
        string EstensioneFilesAggiornamento { get; }

        /// <summary>
        /// Separatore utilizzato nei file CSV.
        /// </summary>
        string SeparatoreCsv { get; }

        /// <summary>
        /// Codifica CSV dichiarata nel file di configurazione.
        /// </summary>
        Encoding CodificaCsv { get; }

        /// <summary>
        /// Indica la presenza obbligatoria di un separatore terminale.
        /// </summary>
        bool SeparatoreTerminaleCsv { get; }

        /// <summary>Età minima del CSV senza manifest. Null richiede il manifest.</summary>
        int? StabilitaSoloCsvSecondi { get; }
    }

    /// <summary>
    /// Definisce il contratto per la gestione
    /// della configurazione applicativa.
    /// </summary>
    internal interface IConfigurazione : IOpzioniSorgente
    {
        /// <summary>
        /// Nome del file di configurazione.
        /// </summary>
        string NomeFileConfigurazione { get; }

        /// <summary>
        /// Nome del file di log.
        /// </summary>
        string NomeFileLog { get; }

        /// <summary>
        /// Riduzione massima percentuale della cardinalità; null disabilita il confronto.
        /// </summary>
        decimal? RiduzioneMassimaCardinalitaPercentuale { get; }

        /// <summary>
        /// Schema TARI.
        /// </summary>
        string SchemaTari { get; }

        /// <summary>
        /// Accesso a SQL Server senza credenziali in chiaro nella stringa di connessione.
        /// </summary>
        AccessoDatabase Accesso { get; }

        /// <summary>
        /// Legge il file di configurazione.
        /// </summary>
        /// <param name="errore">
        /// Messaggio di errore in caso di lettura non riuscita.
        /// </param>
        /// <returns>
        /// Restituisce true se la lettura è avvenuta con successo.
        /// </returns>
        bool Legge(out string errore);

        /// <summary>
        /// Verifica la presenza del file di configurazione.
        /// </summary>
        /// <returns>
        /// Restituisce true se il file è presente.
        /// </returns>
        bool VerificaFile();
    }
}
