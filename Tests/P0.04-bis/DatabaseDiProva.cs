using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ETL.TariUtentiSepi.Tests
{
    // La sessione amministrativa prepara e osserva il database. Il processo ETL
    // usa login separati, SQL o Windows, senza privilegi di server.
    internal sealed class DatabaseDiProva
    {
        public static string Server => $@"lpc:{Environment.MachineName}\SEPITEST";
        private readonly SqlConnection _connessione;
        internal SqlConnection Amministrazione => _connessione;
        public string Nome { get; } = "Collaudo_" + Guid.NewGuid().ToString("N");
        public string Utente => "etl_" + Nome;
        public string Password { get; }

        private DatabaseDiProva(SqlConnection connessione)
        {
            _connessione = connessione;
            Password = GeneraPassword();
        }

        public static string GeneraPassword()
        {
            byte[] casuali = new byte[24];
            using (var generatore = RandomNumberGenerator.Create())
                generatore.GetBytes(casuali);
            return "T9!;=à" + Convert.ToBase64String(casuali);
        }

        public static void Collauda(Action<DatabaseDiProva> prova)
        {
            using var connessione = new SqlConnection(
                $@"Data Source={Server};Initial Catalog=master;Integrated Security=SSPI;Pooling=False;Encrypt=True;TrustServerCertificate=False");
            connessione.Open();
            var db = new DatabaseDiProva(connessione);
            db.Esegue(@"
                IF CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) <> 16
                    OR CONVERT(int, SERVERPROPERTY('EngineEdition')) <> 4
                    OR CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')) <> N'SEPITEST'
                    THROW 51000, 'Richiesto SQL Server 2022 Express su SEPITEST.', 1;");
            Console.WriteLine("Motore SQL Server " + db.Valore(
                @"SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')) + N' - ' +
                         CONVERT(nvarchar(128), SERVERPROPERTY('Edition'))"));

            // Si eliminano solo gli oggetti per i quali CREATE è riuscito in questa esecuzione.
            Console.WriteLine("Creazione database e login temporanei");
            db.Esegue($"CREATE DATABASE [{db.Nome}]");
            try
            {
                db.Esegue($"ALTER DATABASE [{db.Nome}] SET COMPATIBILITY_LEVEL = 160");
                db.Esegue($"CREATE LOGIN [{db.Utente}] WITH PASSWORD = N'{db.Password}'");
                try
                {
                    connessione.ChangeDatabase(db.Nome);
                    db.Prepara();
                    prova(db);
                }
                finally
                {
                    connessione.ChangeDatabase("master");
                    db.Esegue($"DROP LOGIN [{db.Utente}]");
                }
            }
            finally
            {
                db.Esegue($"DROP DATABASE [{db.Nome}]");
            }
        }

        private void Prepara()
        {
            if (_connessione.Database != Nome || (int)Valore(
                "SELECT CAST(compatibility_level AS int) FROM sys.databases WHERE database_id = DB_ID()") != 160)
                throw new InvalidOperationException("Database di prova o compatibilità errati.");

            foreach (string script in new[] { "CreazioneSchema.sql", "CreazioneTabelle.sql", "CreazioneStoredProcedure.sql" })
            {
                Console.WriteLine($"[DDL] {script} - compatibilità 160");
                string testo = File.ReadAllText(Path.Combine("Database", "DDL", script));
                foreach (string batch in Regex.Split(testo, @"(?im)^[ \t]*GO[ \t]*\r?$"))
                    if (!string.IsNullOrWhiteSpace(batch))
                        Esegue(batch);
            }

            // Riproduce le concessioni di alpha.7. Il secondo passaggio deve
            // sostituirle con il solo EXECUTE sullo schema senza ricreare le tabelle.
            Esegue(@"REVOKE EXECUTE ON SCHEMA::tari_utenti_sepi FROM etl_tari_caricamento;
                GRANT SELECT, INSERT ON tari_utenti_sepi.UTENTI TO etl_tari_caricamento;
                GRANT SELECT, INSERT ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI TO etl_tari_caricamento;
                GRANT EXECUTE ON tari_utenti_sepi.PreparaCaricamento TO etl_tari_caricamento;");
            Esegue(File.ReadAllText(Path.Combine("Database", "DDL", "CreazioneStoredProcedure.sql")));
            if ((int)Valore(@"SELECT COUNT(*) FROM sys.database_permissions
                    WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID('etl_tari_caricamento')
                    AND class IN (1, 3) AND state IN ('G', 'W')") != 1)
                throw new InvalidDataException("Concessioni residue al ruolo ETL.");
            Esegue($@"
                CREATE USER [{Utente}] FOR LOGIN [{Utente}];
                ALTER ROLE etl_tari_caricamento ADD MEMBER [{Utente}];");
        }

        public void Esegue(string sql)
        {
            using var comando = new SqlCommand(sql, _connessione);
            comando.ExecuteNonQuery();
        }

        public object Valore(string sql)
        {
            using var comando = new SqlCommand(sql, _connessione);
            return comando.ExecuteScalar();
        }

        // La DMV di sessione include i task già conclusi. Sommare le pagine
        // degli oggetti utente ancora allocate dai task attivi dello stesso login.
        public long SpazioTemporaneo() => (long)Valore($@"
            SELECT ISNULL(MAX((u.user_objects_alloc_page_count - u.user_objects_dealloc_page_count
                + ISNULL(t.pagine, 0)) * 8192), 0)
            FROM tempdb.sys.dm_db_session_space_usage u
            JOIN sys.dm_exec_sessions s ON s.session_id = u.session_id
            OUTER APPLY (SELECT SUM(user_objects_alloc_page_count - user_objects_dealloc_page_count) AS pagine
                         FROM tempdb.sys.dm_db_task_space_usage WHERE session_id = u.session_id) t
            WHERE s.original_login_name = '{Utente}'");

        public DataRow Riepilogo(string sql)
        {
            using var comando = new SqlCommand(sql, _connessione);
            using var lettore = comando.ExecuteReader();
            var tabella = new DataTable();
            tabella.Load(lettore);
            if (!lettore.IsClosed || tabella.Rows.Count != 1)
                throw new InvalidOperationException("Atteso un solo risultato con una riga di riepilogo.");
            return tabella.Rows[0];
        }

        // La SELECT esterna evita che FOR JSON restituisca più frammenti.
        // Con una tabella vuota la sottoquery può produrre SQL NULL.
        public string Utenti() => (string)Valore(@"SELECT ISNULL((
            SELECT * FROM tari_utenti_sepi.UTENTI ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES), N'[]')");

        public string Registro() => (string)Valore(@"SELECT ISNULL((
            SELECT * FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
            ORDER BY aggiornamento FOR JSON PATH, INCLUDE_NULL_VALUES), N'[]')");

        public void VerificaCaricamento(string lotto, string prefisso, int quanti, int lotti)
        {
            using var comando = new SqlCommand(@"
                SELECT codice_soggetto, cognome_denominazione, superficie, ncf,
                       data_inizio_occupazione, data_fine_occupazione, foglio, numero, subalterno,
                       fonte_aggiornamento_ncf
                FROM tari_utenti_sepi.UTENTI ORDER BY codice_soggetto", _connessione);
            using (var righe = comando.ExecuteReader())
            {
                DateTime inizio = new(2024, 2, 29);
                for (int i = 1; i <= quanti; i++)
                {
                    decimal? superficie = i switch { 1 => 1234.56m, 2 => null, 3 => 12m, _ => 0.50m };
                    DateTime? fine = i == 1 ? inizio : i == 2 ? inizio.AddDays(1) : null;
                    if (!righe.Read() || righe.GetString(0) != $"{prefisso}{i:D7}" ||
                        righe.GetString(1) != "Città ’Test’" ||
                        (superficie.HasValue ? righe.GetDecimal(2) != superficie.Value : !righe.IsDBNull(2)) ||
                        (i == 1 ? righe.GetInt16(3) != 3 : !righe.IsDBNull(3)) ||
                        righe.GetDateTime(4) != inizio ||
                        (fine.HasValue ? righe.GetDateTime(5) != fine.Value : !righe.IsDBNull(5)))
                        throw new InvalidOperationException($"Contenuto UTENTI errato alla riga {i}.");
                    if (i == 1
                        ? righe.GetString(6) != "7" || righe.GetString(7) != "45/2" || righe.GetString(8) != "A  01234"
                        : !righe.IsDBNull(6) || !righe.IsDBNull(7) || !righe.IsDBNull(8))
                        throw new InvalidOperationException($"Identificativi catastali errati alla riga {i}.");
                    string fonte = i switch { 2 => "DA  ANAGRAFE", 4 => "DICHIARAZIONE  UTENTE 1234567890", _ => null };
                    if (fonte == null ? !righe.IsDBNull(9) : righe.GetString(9) != fonte)
                        throw new InvalidOperationException($"Fonte aggiornamento NCF errata alla riga {i}.");
                }
                if (righe.Read())
                    throw new InvalidOperationException("Record residui in UTENTI.");
            }

            if ((int)Valore("SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI") != lotti ||
                (int)Valore($@"SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
                    WHERE aggiornamento = '{lotto}' AND cardinalita = {quanti} AND data_ora IS NOT NULL AND id_esecuzione IS NOT NULL") != 1)
                throw new InvalidOperationException("Registro dei lotti o cardinalità errati.");
        }
    }
}
