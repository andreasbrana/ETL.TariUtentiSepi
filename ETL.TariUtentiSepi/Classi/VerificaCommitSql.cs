using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;

namespace ETL.TariUtentiSepi.Classi
{
    // La verifica non riceve la sessione originale e non ripete mai la scrittura.
    internal sealed class VerificaCommitSql
    {
        private readonly AccessoDatabase _accesso;
        private readonly Esecuzione _esecuzione;

        public VerificaCommitSql(AccessoDatabase accesso, Esecuzione esecuzione)
        {
            _accesso = accesso;
            _esecuzione = esecuzione;
        }

        public (string Messaggio, int? Caricate, Recupero Azione) Rileggi(string lotto, int attese)
        {
            SqlConnection connessione = _accesso.ApreConnessione("verifica_commit_connessione");
            SqlTransaction verifica = null;
            try
            {
                verifica = connessione.BeginTransaction(IsolationLevel.Serializable);
                var sql = new ProcedureSql(_accesso.Schema, connessione, verifica);
                sql.AcquisisciBlocco(lotto, verificaCommit: true);
                return LeggiRegistro(sql, lotto, attese);
            }
            finally
            {
                // Il guasto al commit è già noto. La chiusura della sola lettura non deve
                // nascondere la causa né invalidare un riscontro completo su entrambe le tabelle.
                _esecuzione.Rilascia(verifica, "RilascioVerifica", erroreInCorso: true);
                _esecuzione.Rilascia(connessione, "RilascioConnessioneVerifica", erroreInCorso: true);
            }
        }

        private (string Messaggio, int? Caricate, Recupero Azione) LeggiRegistro(
            ProcedureSql sql, string lotto, int attese)
        {
            using var comando = sql.Comando("VerificaCommit", lotto);
            comando.CommandTimeout = 15;
            (string Messaggio, int? Caricate, Recupero Azione) esito;
            var tempo = Stopwatch.StartNew();
            try
            {
                using SqlDataReader riga = comando.ExecuteReader();
                if (!riga.Read())
                    throw new ErroreProcedura("stato del registro non disponibile");

                esito = RegolePubblicazione.ValutaPubblicazione((lotto, _esecuzione.Id, attese), riga.GetInt64(0),
                    (riga.IsDBNull(1) ? null : riga.GetString(1), riga.IsDBNull(2) ? null : riga.GetInt32(2)),
                    (!riga.IsDBNull(3), riga.IsDBNull(4) ? null : riga.GetGuid(4),
                        riga.IsDBNull(5) ? null : riga.GetInt32(5)));
                if (riga.Read())
                    throw new ErroreProcedura("più registrazioni per il lotto");
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("verifica_commit_lettura", comando.CommandTimeout, tempo, causa);
            }
            return esito;
        }
    }
}
