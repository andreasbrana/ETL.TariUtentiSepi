using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Cryptography;

namespace ETL.TariUtentiSepi.Classi
{
    internal sealed class AccessoDatabase
    {
        private readonly string _server;
        private readonly string _nome;
        private readonly string _utente;
        private readonly string _filePassword;
        public string Schema { get; }
        public int TimeoutPreparazioneSecondi { get; }
        public int TimeoutCopiaSecondi { get; }
        private const string Preparazione = "timeout_preparazione_secondi";
        private const string Copia = "timeout_copia_secondi";

        private AccessoDatabase(string server, string nome, string schema, string utente, string filePassword,
            int timeoutPreparazione, int timeoutCopia)
        {
            _server = server;
            _nome = nome;
            Schema = schema;
            _utente = utente;
            _filePassword = filePassword;
            TimeoutPreparazioneSecondi = timeoutPreparazione;
            TimeoutCopiaSecondi = timeoutCopia;
        }

        // La sezione ammette solo opzioni note. Nessun valore dell'INI finisce negli errori.
        public static AccessoDatabase Legge(string[] righe, string ini)
        {
            var parametri = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool trovata = false, attiva = false;
            foreach (string riga in righe)
            {
                string testo = riga.Trim();
                if (testo.StartsWith("["))
                {
                    attiva = testo.Equals("[DATABASE]", StringComparison.OrdinalIgnoreCase);
                    if (attiva && trovata)
                        throw new ErroreProcedura("Sezione DATABASE duplicata.");
                    trovata |= attiva;
                    continue;
                }
                if (!attiva || testo.Length == 0 || testo.StartsWith(";") || testo.StartsWith("#"))
                    continue;

                int separatore = testo.IndexOf('=');
                string chiave = separatore < 1 ? "" : testo.Substring(0, separatore).Trim().ToLowerInvariant();
                if (chiave == "password")
                    throw new ErroreProcedura("Password in chiaro vietata nell'INI. Usare autenticazione Windows o file_password DPAPI.");
                if (chiave is not ("server" or "nome" or "schema" or "autenticazione" or "utente" or "file_password"
                    or Preparazione or Copia))
                    throw new ErroreProcedura("Parametro DATABASE non riconosciuto.");
                if (parametri.ContainsKey(chiave))
                    throw new ErroreProcedura("Parametro DATABASE duplicato.");
                parametri.Add(chiave, testo.Substring(separatore + 1).Trim());
            }

            string Obbligatorio(string chiave)
            {
                if (!parametri.TryGetValue(chiave, out string valore) || valore.Length == 0)
                    throw new ErroreProcedura($"Parametro DATABASE-{chiave} non impostato.");
                return valore;
            }

            int LeggeTimeout(string chiave, int predefinito)
            {
                if (!parametri.TryGetValue(chiave, out string valore))
                    return predefinito;
                if (!int.TryParse(valore, NumberStyles.None, CultureInfo.InvariantCulture, out int secondi) ||
                    secondi is < 1 or > 3600)
                    throw new ErroreProcedura($"Parametro DATABASE-{chiave} non valido (attesi da 1 a 3600 secondi interi).");
                return secondi;
            }

            int preparazione = LeggeTimeout(Preparazione, 60);
            int copia = LeggeTimeout(Copia, 120);
            string server = Obbligatorio("server");
            string nome = Obbligatorio("nome");
            string schema = Obbligatorio("schema");
            switch (Obbligatorio("autenticazione").ToLowerInvariant())
            {
                case "windows":
                    if (parametri.ContainsKey("utente") || parametri.ContainsKey("file_password"))
                        throw new ErroreProcedura("Autenticazione Windows incompatibile con credenziali SQL.");
                    return new AccessoDatabase(server, nome, schema, null, null, preparazione, copia);
                case "sql":
                    string utente = Obbligatorio("utente");
                    string file = Obbligatorio("file_password");
                    string percorso = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ini)), file));
                    if (percorso.StartsWith(@"\\", StringComparison.Ordinal) ||
                        !percorso.EndsWith(".dpapi", StringComparison.OrdinalIgnoreCase))
                        throw new ErroreProcedura("Usare un file_password locale con estensione .dpapi.");
                    return new AccessoDatabase(server, nome, schema, utente, percorso, preparazione, copia);
                default:
                    throw new ErroreProcedura("Parametro DATABASE-autenticazione non valido. Usare windows o sql.");
            }
        }

        internal SqlConnectionStringBuilder Opzioni(int timeout) => new()
        {
            DataSource = _server,
            InitialCatalog = _nome,
            IntegratedSecurity = _utente == null,
            Encrypt = true,
            TrustServerCertificate = false,
            PersistSecurityInfo = false,
            Pooling = false,
            ConnectRetryCount = 0,
            Enlist = false,
            ConnectTimeout = timeout
        };

        // Sia l'apertura iniziale sia la verifica del commit usano una sessione nuova.
        public SqlConnection ApreConnessione(bool verificaCommit = false)
        {
            int timeout = verificaCommit ? 5 : 15;
            using SecureString password = _utente == null ? null : LeggePassword();
            string opzioni = Opzioni(timeout).ConnectionString;
            SqlConnection connessione = password == null
                ? new SqlConnection(opzioni)
                : new SqlConnection(opzioni, new SqlCredential(_utente, password));
            var tempo = Stopwatch.StartNew();
            try
            {
                connessione.Open();
                return connessione;
            }
            catch (Exception causa)
            {
                var scadenza = ErroreProcedura.TimeoutScaduto(causa)
                    ? ErroreProcedura.PerTimeout(verificaCommit ? "verifica_commit_connessione" : "connessione",
                        timeout, tempo, causa)
                    : null;
                try
                {
                    connessione.Dispose();
                }
                catch (Exception rilascio)
                {
                    Exception iniziale = scadenza ?? causa;
                    throw new ErroreProcedura($"{ErroreProcedura.Descrive(iniziale)} - " +
                        $"secondario=RilascioConnessione ({ErroreProcedura.Descrive(rilascio)})", iniziale);
                }
                if (scadenza != null)
                    throw scadenza;
                throw;
            }
        }

        private SecureString LeggePassword()
        {
            byte[] dati = null;
            var password = new SecureString();
            try
            {
                using var file = new FileStream(_filePassword, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (file.Length is <= 0 or > 16384)
                    throw new InvalidDataException();
                using var lettore = new BinaryReader(file);
                dati = ProtectedData.Unprotect(lettore.ReadBytes((int)file.Length), null, DataProtectionScope.CurrentUser);
                if (dati.Length is < 2 or > 256 || dati.Length % 2 != 0)
                    throw new InvalidDataException();

                // UTF-16LE senza BOM, come nello script di provisioning. Evita una stringa in chiaro.
                for (int i = 0; i < dati.Length; i += 2)
                    password.AppendChar((char)(dati[i] | dati[i + 1] << 8));
                password.MakeReadOnly();
                return password;
            }
            catch (Exception causa)
            {
                password.Dispose();
                throw new ErroreProcedura("credenziale DPAPI non disponibile o non valida per il profilo Windows", causa);
            }
            finally
            {
                if (dati != null)
                    Array.Clear(dati, 0, dati.Length);
            }
        }
    }
}
