using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;

namespace ETL.TariUtentiSepi.Classi
{
    // Una sola copia per tentativo, in due passaggi sulla transazione del pubblicatore.
    internal sealed class CopiaUtenzeSql
    {
        private readonly ProcedureSql _sql;
        private readonly Esecuzione _esecuzione;
        private readonly int _limite;
        private readonly Stopwatch _tempo = new();

        public CopiaUtenzeSql(ProcedureSql sql, Esecuzione esecuzione, int limite)
        {
            _sql = sql;
            _esecuzione = esecuzione;
            _limite = limite;
        }

        public void CaricaStaging(LottoValidato lotto)
        {
            Misura("staging", () =>
            {
                using (var crea = _sql.CreaStaging())
                    Esegui(crea);

                using (var righe = lotto.ApriRighe())
                using (var comando = _sql.Comando("CaricaStaging"))
                {
                    var batch = new BatchUtenze(righe);
                    comando.Parameters.Add("@esecuzione", SqlDbType.UniqueIdentifier).Value = _esecuzione.Id;
                    var parametro = comando.Parameters.Add("@righe", SqlDbType.NVarChar, -1);
                    while (true)
                    {
                        parametro.Value = batch.Prossimo();
                        if (parametro.Value == null)
                            break;
                        Esegui(comando);
                        parametro.Value = null; // Liberare il gruppo prima di costruire il successivo.
                    }
                }

                using var verifica = _sql.ComandoStaging("VerificaStaging", _esecuzione.Id, lotto.Conteggio);
                Esegui(verifica);
            });
        }

        public void InserisciUtenze(int attese)
        {
            Misura("inserimento dati", () =>
            {
                using var comando = _sql.ComandoStaging("InserisciUtenze", _esecuzione.Id, attese);
                Esegui(comando);
            });
        }

        private void Esegui(SqlCommand comando)
        {
            double residuo = _limite - _tempo.Elapsed.TotalSeconds;
            if (residuo <= 0)
                throw new TimeoutException();
            comando.CommandTimeout = (int)Math.Ceiling(residuo);
            comando.ExecuteNonQuery();
            if (_tempo.Elapsed.TotalSeconds >= _limite)
                throw new TimeoutException();
        }

        // Il cronometro riprende dopo il ricontrollo del file e la preparazione.
        // Il limite comprende serializzazione, tutti i gruppi, verifica e copia finale.
        private void Misura(string fase, Action operazione)
        {
            _tempo.Start();
            try
            {
                operazione();
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("copia", _limite, _tempo, causa);
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"{fase} fallito ({ErroreProcedura.Descrive(causa)})", causa);
            }
            finally
            {
                _tempo.Stop();
                _esecuzione.CopiaMs = _tempo.ElapsedMilliseconds;
            }
        }
    }
}
