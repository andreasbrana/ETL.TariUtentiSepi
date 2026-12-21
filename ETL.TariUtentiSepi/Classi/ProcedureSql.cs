using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;

namespace ETL.TariUtentiSepi.Classi
{
    // Unico punto di costruzione dei comandi. I nomi delle procedure sono costanti
    // applicative, i valori passano esclusivamente come parametri RPC.
    internal sealed class ProcedureSql
    {
        private readonly string _schema;
        private readonly SqlConnection _connessione;
        private readonly SqlTransaction _transazione;

        public ProcedureSql(string schema, SqlConnection connessione, SqlTransaction transazione = null)
        {
            _schema = "[" + schema.Replace("]", "]]") + "]";
            _connessione = connessione;
            _transazione = transazione;
        }

        public SqlCommand Comando(string nome, string lotto = null)
        {
            var comando = new SqlCommand($"{_schema}.[{nome}]", _connessione, _transazione)
            {
                CommandType = CommandType.StoredProcedure
            };
            if (lotto != null)
                comando.Parameters.Add("@lotto", SqlDbType.Char, 8).Value = lotto;
            return comando;
        }

        // Unico batch di testo, fisso e senza parametri. Una #temporanea creata
        // dentro una procedura scomparirebbe al ritorno dalla chiamata.
        public SqlCommand CreaStaging()
        {
            using var lettore = new StreamReader(typeof(ProcedureSql).Assembly.GetManifestResourceStream("StagingUtenze.sql"));
            return new SqlCommand(lettore.ReadToEnd(), _connessione, _transazione);
        }

        public SqlCommand ComandoStaging(string nome, Guid esecuzione, int attese)
        {
            var comando = Comando(nome);
            comando.Parameters.Add("@esecuzione", SqlDbType.UniqueIdentifier).Value = esecuzione;
            comando.Parameters.Add("@attese", SqlDbType.Int).Value = attese;
            return comando;
        }

        public void AcquisisciBlocco(string lotto, bool verificaCommit = false)
        {
            const int limite = 10;
            string operazione = verificaCommit ? "verifica_commit_blocco" : "blocco";
            using var comando = Comando("AcquisisciBlocco");
            var tempo = Stopwatch.StartNew();
            object esito;
            try
            {
                esito = comando.ExecuteScalar();
            }
            catch (Exception causa) when (ErroreProcedura.TimeoutScaduto(causa))
            {
                // Il comando può scadere prima che SQL restituisca il risultato di sp_getapplock.
                throw ErroreProcedura.PerTimeout(operazione, comando.CommandTimeout, tempo, causa);
            }
            if (esito is -1)
                throw ErroreProcedura.PerTimeout(operazione, limite, tempo);
            if (esito is not (0 or 1))
                throw new ErroreProcedura($"blocco di caricamento non acquisito per il lotto {lotto}");
        }

        public void VerificaSchema()
        {
            using var comando = Comando("VerificaSchema");
            using var riga = comando.ExecuteReader();
            if (!riga.Read() || riga.GetInt32(0) != 1)
                throw new ErroreProcedura("colonna id_esecuzione assente o incompatibile nel registro, verificare la migrazione P0.05-bis");
            if (riga.GetInt32(1) != 4)
                throw new ErroreProcedura("tipi o nullabilità incompatibili in UTENTI, verificare la migrazione P0.09");
        }

        public long ContaUtenti()
        {
            using var comando = Comando("ContaUtenti");
            return (long)comando.ExecuteScalar();
        }

        public void Registra(string lotto, int cardinalita, Guid esecuzione)
        {
            try
            {
                using var comando = Comando("RegistraLotto", lotto);
                comando.Parameters.Add("@cardinalita", SqlDbType.Int).Value = cardinalita;
                comando.Parameters.Add("@esecuzione", SqlDbType.UniqueIdentifier).Value = esecuzione;
                comando.ExecuteNonQuery();
            }
            catch (Exception causa)
            {
                throw new ErroreProcedura($"aggiornamento registro fallito ({ErroreProcedura.Descrive(causa)})", causa);
            }
        }

        public void VerificaRegistrazione(string lotto, int cardinalita, Guid esecuzione)
        {
            // Lettura separata per osservare anche gli effetti dei trigger.
            using var comando = Comando("LeggiRegistrazione", lotto);
            using SqlDataReader lettore = comando.ExecuteReader();
            if (!lettore.Read() || lettore.IsDBNull(0) || lettore.GetInt32(0) != cardinalita ||
                lettore.IsDBNull(1) || lettore.GetGuid(1) != esecuzione || lettore.Read())
                throw new ErroreProcedura(
                    $"riconciliazione registro fallita per il lotto {lotto}, attesa una registrazione con cardinalità {cardinalita}");
        }
    }
}
