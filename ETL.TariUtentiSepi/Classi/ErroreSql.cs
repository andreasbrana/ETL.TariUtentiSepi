using System;
using System.Data.SqlClient;

namespace ETL.TariUtentiSepi.Classi
{
    internal static class ErroreSql
    {
        internal static int? Numero(Exception causa) => (causa as SqlException)?.Number;
        internal static bool Autorizzazione(Exception causa) => Numero(causa) == 229;
        internal static bool Timeout(Exception causa) => Numero(causa) == -2;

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
    }
}
