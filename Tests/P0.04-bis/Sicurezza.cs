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
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'SELECT') = 1
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'INSERT') = 1
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'SELECT') = 1
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'INSERT') = 1
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'ALTER') = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'DELETE') = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI', 'OBJECT', 'UPDATE') = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'DELETE') = 0
                    AND HAS_PERMS_BY_NAME('tari_utenti_sepi.UTENTI_AGGIORNAMENTI', 'OBJECT', 'UPDATE') = 0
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

            const string procedura = "tari_utenti_sepi.PreparaCaricamento";
            RifiutaComando(sql, "EXEC " + procedura, 51003);
            Superato("Procedura senza transazione respinta");
            using (SqlTransaction transazione = sql.BeginTransaction())
                RifiutaComando(sql, "EXEC " + procedura, 51004, transazione);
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
