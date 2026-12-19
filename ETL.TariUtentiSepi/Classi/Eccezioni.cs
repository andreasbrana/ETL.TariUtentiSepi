using System;
using System.Data.SqlClient;
using System.Diagnostics;

namespace ETL.TariUtentiSepi.Classi
{
    /// <summary>Diagnostica applicativa priva di valori del CSV e credenziali.</summary>
    internal sealed class ErroreProcedura : InvalidOperationException
    {
        public ErroreProcedura(string messaggio, Exception causa = null) : base(messaggio, causa) { }

        private bool Timeout { get; set; }

        // SqlClient può incapsulare il timeout. Non dipendere dalla lingua del server.
        public static bool TimeoutScaduto(Exception errore)
        {
            for (Exception causa = errore; causa != null; causa = causa.InnerException)
                if (causa is ErroreProcedura { Timeout: true } or TimeoutException or SqlException { Number: -2 })
                    return true;
            return false;
        }

        // La sessione può essere già terminata quando SqlClient riceve l'errore.
        public static bool SessioneInterrotta(Exception errore)
        {
            for (Exception causa = errore; causa != null; causa = causa.InnerException)
                if (causa is SqlException sql)
                    foreach (SqlError dettaglio in sql.Errors)
                        if (dettaglio.Class >= 20 || dettaglio.Number == 596)
                            return true;
            return false;
        }

        public static ErroreProcedura PerTimeout(string operazione, int limite, Stopwatch tempo, Exception causa = null) =>
            new($"timeout operazione={operazione} limite_s={limite} attesa_ms={tempo.ElapsedMilliseconds}", causa) { Timeout = true };

        // I messaggi dei provider possono contenere dati del CSV, percorsi o informazioni di accesso.
        public static string Descrive(Exception errore) => errore switch
        {
            ErroreProcedura => errore.Message,
            SqlException sql => $"errore SQL {sql.Number}",
            _ => $"errore imprevisto ({errore.GetType().Name})"
        };
    }

    // Definisce l'eccezione personalizzata NomeException
    public class NomeException : Exception
    {
        // Costruttore predefinito
        public NomeException() : base() { }

        // Costruttore con un messaggio di errore
        public NomeException(string messaggio) : base(messaggio) { }

        // Costruttore con un messaggio di errore e un'eccezione interna
        public NomeException(string messaggio, Exception innerException)
            : base(messaggio, innerException) { }

        // Puoi aggiungere ulteriori proprietà o metodi se necessario
        public int codiceErrore { get; set; }
    }
}
