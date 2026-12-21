using System;
using System.Data.SqlClient;
using System.IO;
using ETL.TariUtentiSepi.Classi;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private const string PrivilegiApplicativi = @"
                SELECT CASE WHEN ORIGINAL_LOGIN() = @utente
                    AND IS_SRVROLEMEMBER('sysadmin') = 0 AND IS_ROLEMEMBER('db_owner') = 0
                    AND IS_ROLEMEMBER('db_ddladmin') = 0 AND IS_ROLEMEMBER('db_datawriter') = 0
                    AND IS_ROLEMEMBER('db_datareader') = 0 AND IS_ROLEMEMBER('etl_tari_caricamento') = 1
                    AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE') = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi', 'SCHEMA', 'EXECUTE') = 1
                    AND NOT EXISTS (SELECT 1 FROM sys.fn_my_permissions(N'tari_utenti_sepi', 'SCHEMA')
                                    WHERE permission_name <> N'EXECUTE')
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'SELECT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'INSERT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'UPDATE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'DELETE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'ALTER'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'CONTROL'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'REFERENCES'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'SELECT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'INSERT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'UPDATE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'DELETE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'ALTER'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'CONTROL'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'REFERENCES'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'SELECT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'INSERT'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'UPDATE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'DELETE'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'ALTER'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'CONTROL'), 0) = 0
                    AND ISNULL(HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_ESECUZIONI', 'OBJECT', 'REFERENCES'), 0) = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.PreparaCaricamento', 'OBJECT', 'EXECUTE') = 1
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.PreparaCaricamento', 'OBJECT', 'ALTER') = 0
                THEN 1 ELSE 0 END";

        private void VerificaP006()
        {
            string utenti = _db.Utenti();
            string registro = _db.Registro();
            string file = Path.Combine(_cartella, "test.dpapi");
            byte[] protetta = File.ReadAllBytes(file);
            string input = Csv("B", 3);
            try
            {
                File.Delete(file);
                VerificaInvarianza("File DPAPI assente", "20261202", input, "credenziale DPAPI non disponibile");
                File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
                VerificaInvarianza("File DPAPI corrotto", "20261202", input, "credenziale DPAPI non disponibile");
            }
            finally
            {
                File.WriteAllBytes(file, protetta);
            }

            // L'identità Windows del runner è amministrativa. La prova integrata esegue solo una SELECT.
            string[] windows = { "[DATABASE]", "server=" + DatabaseDiProva.Server, "nome=" + _db.Nome,
                "schema=tari_utenti_sepi", "autenticazione=windows" };
            using (SqlConnection integrata = AccessoDatabase.Legge(windows, Ini).ApreConnessione())
            using (SqlCommand comando = new("SELECT CONVERT(nvarchar(40), CONNECTIONPROPERTY('auth_scheme'))", integrata))
            {
                if (comando.ExecuteScalar() is not ("NTLM" or "KERBEROS" or "NEGOTIATE"))
                    throw new InvalidDataException("Identità Windows non utilizzata.");
            }
            Superato("Apertura integrata Windows in sola lettura");

            var configurazione = new Configurazione(Ini);
            if (!configurazione.Legge(out _) || File.ReadAllText(Ini).Contains(_db.Password))
                throw new InvalidDataException("Configurazione SQL o protezione del segreto non conforme.");

            using SqlConnection sql = configurazione.Accesso.ApreConnessione();
            using (SqlCommand verifica = new(PrivilegiApplicativi, sql))
            {
                verifica.Parameters.AddWithValue("@utente", _db.Utente);
                if ((int)verifica.ExecuteScalar() != 1 || sql.ConnectionString.Contains(_db.Password))
                    throw new InvalidDataException("Permessi del login SQL o protezione della connessione errati.");
            }
            Superato("Login SQL con i soli privilegi applicativi");

            RifiutaComando(sql, "DELETE FROM tari_utenti_sepi.UTENTI WHERE 1 = 0", 229);
            Superato("Cancellazione diretta negata");

            foreach (string tabella in new[] { "UTENTI", "UTENTI_AGGIORNAMENTI", "UTENTI_ESECUZIONI" })
            {
                string nome = "tari_utenti_sepi." + tabella;
                string colonna = tabella == "UTENTI" ? "ncf" : tabella == "UTENTI_ESECUZIONI" ? "lette" : "cardinalita";
                RifiutaComando(sql, $"SELECT TOP (0) * FROM {nome}", 229);
                RifiutaComando(sql, $"INSERT INTO {nome} ({colonna}) SELECT 1 WHERE 1 = 0", 229);
                RifiutaComando(sql, $"UPDATE {nome} SET {colonna} = 1 WHERE 1 = 0", 229);
                RifiutaComando(sql, $"DELETE FROM {nome} WHERE 1 = 0", 229);
                Superato("P2.02 - SELECT, INSERT, UPDATE e DELETE diretti negati su " + tabella);
            }

            RifiutaComando(sql, "EXEC tari_utenti_sepi.RegistraEsecuzione N'{}', 1", 51042);
            Superato("P2.04 - Ripristino amministrativo negato al servizio");
            const string id = "'11111111-1111-1111-1111-111111111111'";
            foreach (string chiamata in new[] {
                "EXEC tari_utenti_sepi.CaricaStaging N'[]', " + id,
                "EXEC tari_utenti_sepi.VerificaStaging " + id + ", 3",
                "EXEC tari_utenti_sepi.InserisciUtenze " + id + ", 3",
                "EXEC tari_utenti_sepi.RegistraLotto '20261202', 3, '11111111-1111-1111-1111-111111111111'"
            })
            {
                RifiutaComando(sql, chiamata, 51003);
                using var senzaBlocco = sql.BeginTransaction();
                RifiutaComando(sql, chiamata, 51004, senzaBlocco);
            }
            Superato("P2.02 - Copia e registrazione richiedono transazione e blocco");

            // Il rifiuto avviene prima di proiettare i campi e prima di inserire righe.
            foreach (string valore in new[] {
                "N'{}'", "N'[]'", "N'[' + REPLICATE(CONVERT(nvarchar(max), N'[],'), 10000) + N'[]]'"
            })
            {
                using var conBlocco = sql.BeginTransaction();
                RifiutaComando(sql, $@"EXEC tari_utenti_sepi.AcquisisciBlocco;
                    DECLARE @righe nvarchar(max) = {valore};
                    EXEC tari_utenti_sepi.CaricaStaging @righe, {id};", 51011, conBlocco);
            }
            Superato("P2.02 - Rifiuto di oggetto, batch vuoto o con oltre 10.000 righe");

            const string procedura = "tari_utenti_sepi.PreparaCaricamento";
            const string prepara = "EXEC " + procedura + " " + id + ", 3";
            RifiutaComando(sql, prepara, 51003);
            Superato("Procedura senza transazione respinta");
            using (SqlTransaction transazione = sql.BeginTransaction())
                RifiutaComando(sql, prepara, 51004, transazione);
            if (utenti != _db.Utenti() || registro != _db.Registro())
                throw new InvalidDataException("Dati modificati senza il blocco richiesto.");
            Superato("Procedura senza blocco esclusivo respinta");

            _db.Esegue($"DENY EXECUTE ON {procedura} TO [{_db.Utente}]");
            try
            {
                VerificaInvarianza("Permesso EXECUTE negato", "20261202", input,
                    "preparazione del caricamento fallita (errore SQL 229)");
            }
            finally
            {
                _db.Esegue($"REVOKE EXECUTE ON {procedura} FROM [{_db.Utente}]");
            }
        }

        private static void RifiutaComando(SqlConnection connessione, string sql, int numero, SqlTransaction transazione = null)
        {
            using SqlCommand comando = new(sql, connessione, transazione);
            try
            {
                comando.ExecuteNonQuery();
            }
            catch (SqlException errore) when (errore.Number == numero)
            {
                return;
            }
            throw new InvalidDataException($"Operazione non respinta, atteso errore SQL {numero}.");
        }
    }
}
