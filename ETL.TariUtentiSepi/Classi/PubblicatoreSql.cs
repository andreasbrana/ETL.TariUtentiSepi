using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;

namespace ETL.TariUtentiSepi.Classi
{
    // Unico proprietario della sessione di pubblicazione e della transazione esterna.
    internal sealed class PubblicatoreSql : ISessionePubblicazione
    {
        private readonly AccessoDatabase _accesso;
        private readonly decimal? _soglia;
        private readonly Esecuzione _esecuzione;
        private readonly Action<SqlTransaction> _conferma;
        private SqlConnection _connessione;

        public PubblicatoreSql(AccessoDatabase accesso, decimal? soglia, Esecuzione esecuzione,
            Action<SqlTransaction> conferma = null)
        {
            _accesso = accesso;
            _soglia = soglia;
            _esecuzione = esecuzione;
            _conferma = conferma ?? (transazione => transazione.Commit());
        }

        public void Dispose() => _connessione?.Dispose();

        public void Apri()
        {
            try
            {
                _connessione = _accesso.ApreConnessione();
                var sql = new ProcedureSql(_accesso.Schema, _connessione);
                using var comando = sql.Comando("VerificaInstallazione");
                if (comando.ExecuteScalar() is not 1)
                    throw new ErroreProcedura("tabelle Tari assenti");
            }
            catch (Exception causa)
            {
                // Il chiamante rilascia il database anche in errore. Conservare qui la causa
                // per la classificazione dei timeout e dei permessi, senza esporre i dati di accesso.
                string dettaglio = causa switch
                {
                    SqlException { Number: 53 } => "server non trovato",
                    SqlException { Number: 4060 } => "database non valido",
                    SqlException { Number: 18456 } => "credenziali non valide",
                    SqlException { Number: 10054 } => "errore di rete",
                    _ => ErroreProcedura.Descrive(causa)
                };
                throw new ErroreProcedura($"database non disponibile ({dettaglio})", causa);
            }
        }

        public bool GiaAcquisito(string lotto)
        {
            var sql = new ProcedureSql(_accesso.Schema, _connessione);
            using var comando = sql.Comando("GiaAcquisito", lotto);
            return (int)comando.ExecuteScalar() != 0;
        }

        public (EsitoImportazione Esito, int Cardinalita) Pubblica(LottoValidato lotto)
        {
            if (lotto == null)
                throw new ErroreProcedura("lotto non validato");
            lotto.IniziaPubblicazione(_esecuzione);
            Guid esecuzione = _esecuzione.Id;
            int cardinalita = 0;
            bool commitAvviato = false, completata = false;
            Exception erroreCommit;
            SqlTransaction transazione = _connessione.BeginTransaction();
            try
            {
                try
                {
                    var sql = new ProcedureSql(_accesso.Schema, _connessione, transazione);
                    _esecuzione.Fase = Fase.Concorrenza;
                    sql.AcquisisciBlocco(lotto.Lotto);
                    if (GiaPubblicato(sql, lotto.Lotto))
                    {
                        _esecuzione.RecuperoLotto = Recupero.NonRipetere;
                        transazione.Commit();
                        completata = true;
                        return (EsitoImportazione.GiaAcquisito, 0);
                    }

                    _esecuzione.Fase = Fase.Integrita;
                    sql.VerificaSchema();
                    VerificaCardinalita(sql, lotto.Conteggio);
                    lotto.RicontrollaConsegna();
                    _esecuzione.Fase = Fase.Caricamento;
                    Prepara(sql);
                    Copia(sql, lotto);
                    _esecuzione.Fase = Fase.Integrita;
                    cardinalita = Riconcilia(sql, lotto);
                    _esecuzione.Fase = Fase.Registro;
                    sql.Registra(lotto.Lotto, cardinalita, esecuzione);
                    _esecuzione.Fase = Fase.Integrita;
                    sql.VerificaRegistrazione(lotto.Lotto, cardinalita, esecuzione);
                    Riconcilia(sql, lotto);
                }
                catch (Exception erroreCaricamento)
                {
                    try
                    {
                        transazione.Rollback();
                        // SqlClient può tornare da Rollback senza inviare il comando se la
                        // sessione è già terminata. In tal caso manca il riscontro del server.
                        if (_connessione.State != ConnectionState.Open ||
                            ErroreSql.SessioneInterrotta(erroreCaricamento))
                            throw new ErroreProcedura("sessione SQL interrotta, rollback non confermato");
                    }
                    catch (Exception erroreRollback)
                    {
                        string origine = _esecuzione.Categoria(erroreCaricamento);
                        _esecuzione.Fase = Fase.Rollback;
                        _esecuzione.Caricate = null;
                        _esecuzione.Annota("Rollback", erroreRollback);
                        throw new ErroreProcedura(
                            $"origine={origine} ({ErroreProcedura.Descrive(erroreCaricamento)}). Rollback non riuscito",
                            new AggregateException(erroreCaricamento, erroreRollback));
                    }
                    throw;
                }

                // Da qui in poi un errore non dimostra che SQL Server abbia annullato la scrittura.
                _esecuzione.Fase = Fase.Commit;
                _esecuzione.Caricate = null;
                commitAvviato = true;
                _conferma(transazione);
                // Una chiusura fallita dopo la risposta non rende incerto il commit.
                _esecuzione.Caricate = cardinalita;
                completata = true;
                return (EsitoImportazione.Importato, cardinalita);
            }
            catch (Exception errore) when (commitAvviato)
            {
                erroreCommit = errore;
            }
            finally
            {
                _esecuzione.Rilascia(transazione, "RilascioTransazione", erroreInCorso: !completata);
            }

            // Solo l'assenza di una risposta al COMMIT richiede la rilettura.
            throw DiagnosticaCommit(lotto.Lotto, cardinalita, erroreCommit);
        }

        // L'anomalia di comunicazione resta un fallimento per lo scheduler (P0.04).
        // La verifica non ripete mai il caricamento né il commit.
        private ErroreProcedura DiagnosticaCommit(string lotto, int attese, Exception errore)
        {
            string contesto = $"errore al commit del lotto {lotto} " +
                $"({ErroreProcedura.Descrive(errore)})";
            try
            {
                _connessione.Close();
                var esito = new VerificaCommitSql(_accesso, _esecuzione).Rileggi(lotto, attese);
                _esecuzione.Caricate = esito.Caricate;
                _esecuzione.RecuperoLotto = esito.Azione;
                return new ErroreProcedura($"{contesto} - {esito.Messaggio}", errore);
            }
            catch (Exception verifica)
            {
                _esecuzione.Annota("VerificaCommit", verifica);
                return new ErroreProcedura(
                    $"{contesto} - esito incerto, verifica non riuscita",
                    new AggregateException(errore, verifica));
            }
        }

        private bool GiaPubblicato(ProcedureSql sql, string candidato)
        {
            using var comando = sql.Comando("CercaLotto", candidato);
            object lotto = comando.ExecuteScalar();
            if (lotto == null)
                return false;
            if (candidato.Equals(lotto))
                return true;

            _esecuzione.RecuperoLotto = Recupero.NonRipetere;
            throw new ErroreProcedura($"lotto {candidato} superato da un aggiornamento più recente");
        }

        private void VerificaCardinalita(ProcedureSql sql, int attuale)
        {
            if (!_soglia.HasValue)
                return;
            using var comando = sql.Comando("UltimaCardinalita");
            object precedente = comando.ExecuteScalar();
            if (precedente == null)
            {
                if (sql.ContaUtenti() != 0)
                    throw new ErroreProcedura(
                        "cardinalità di riferimento assente con dati già presenti in UTENTI. Aggiornamento annullato");
                return;
            }

            // Non si usa una cardinalità storica nulla o zero come riferimento valido.
            if (!(precedente is int cardinalitaPrecedente) || cardinalitaPrecedente <= 0)
                throw new ErroreProcedura(
                    "cardinalità dell'ultimo aggiornamento non valida. Aggiornamento annullato");

            RegolePubblicazione.VerificaRiduzioneCardinalita(attuale, cardinalitaPrecedente, _soglia.Value);
        }

        private void Prepara(ProcedureSql sql)
        {
            int limite = _accesso.TimeoutPreparazioneSecondi;
            var tempo = Stopwatch.StartNew();
            try
            {
                using var comando = sql.Comando("PreparaCaricamento");
                comando.CommandTimeout = limite;
                comando.ExecuteNonQuery();
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("preparazione", limite, tempo, causa);
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"preparazione del caricamento fallita ({ErroreProcedura.Descrive(causa)})", causa);
            }
            finally
            {
                _esecuzione.PreparazioneMs = tempo.ElapsedMilliseconds;
            }
        }

        private void Copia(ProcedureSql sql, LottoValidato lotto)
        {
            int limite = _accesso.TimeoutCopiaSecondi;
            var tempo = Stopwatch.StartNew();
            try
            {
                using var righe = lotto.ApriRighe();
                var batch = new BatchUtenze(righe);
                using var comando = sql.Comando("InserisciUtenze");
                var parametro = comando.Parameters.Add("@righe", SqlDbType.NVarChar, -1);

                // Un unico limite per tutti i gruppi, inclusa la serializzazione.
                while (true)
                {
                    parametro.Value = batch.Prossimo();
                    if (parametro.Value == null)
                        break;
                    double residuo = limite - tempo.Elapsed.TotalSeconds;
                    if (residuo <= 0)
                        throw new TimeoutException();
                    comando.CommandTimeout = (int)Math.Ceiling(residuo);
                    comando.ExecuteNonQuery();
                    parametro.Value = null; // Non trattenere il batch durante la costruzione del successivo.
                    if (tempo.Elapsed.TotalSeconds >= limite)
                        throw new TimeoutException();
                }
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                throw ErroreProcedura.PerTimeout("copia", limite, tempo, causa);
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"inserimento dati fallito ({ErroreProcedura.Descrive(causa)})", causa);
            }
            finally
            {
                _esecuzione.CopiaMs = tempo.ElapsedMilliseconds;
            }
        }

        private static int Riconcilia(ProcedureSql sql, LottoValidato lotto)
        {
            long presenti = sql.ContaUtenti();
            int attese = lotto.Conteggio;
            if (presenti != attese)
                throw new ErroreProcedura(
                    $"riconciliazione UTENTI fallita per il lotto {lotto.Lotto}, attese={attese}, presenti={presenti}");

            return (int)presenti;
        }
    }
}
