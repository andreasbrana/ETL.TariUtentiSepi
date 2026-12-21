using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private ProfiloWindows _profilo;
        private string _nuovaPassword;

        private void VerificaP105()
        {
            Console.WriteLine($"[TEST] {_argomenti} - P1.05 - Profilo Windows temporaneo");
            using var profilo = new ProfiloWindows(_cartella);
            string login = profilo.Login;
            _db.Esegue($"CREATE LOGIN [{login}] FROM WINDOWS");
            try
            {
                _db.Esegue($@"CREATE USER [{login}] FOR LOGIN [{login}];
                    ALTER ROLE etl_tari_caricamento ADD MEMBER [{login}];");
                VerificaRotazione(profilo);
                string sql = File.ReadAllText(Ini);
                string windows = sql.Substring(0, sql.IndexOf("autenticazione=sql", StringComparison.Ordinal))
                    + "autenticazione=windows";
                VerificaCertificato(sql, windows);
                Carica("P1.05 - SQL dopo il ripristino della fiducia TLS", "20260703", "C", 3, 3);

                VerificaDiniego(_db.Utente, "tari_utenti_sepi.RegistraLotto", "20260704", "D",
                    "aggiornamento registro fallito (errore SQL 229)");
                Carica("P1.05 - SQL con il solo ruolo dopo il rollback", "20260704", "D", 3, 4);

                File.WriteAllText(Ini, windows);
                VerificaIdentita(login, integrata: true);
                Carica("P1.05 - Autenticazione Windows con il solo ruolo ETL", "20260705", "E", 3, 5);
                VerificaDiniego(login, "tari_utenti_sepi.PreparaCaricamento", "20260706", "F",
                    "preparazione del caricamento fallita (errore SQL 229)");
                Carica("P1.05 - Windows dopo il ripristino di EXECUTE", "20260706", "F", 3, 6);
                VerificaInvarianza("P1.05 - Duplicato dopo il ripristino", "20260706", Csv("F", 3),
                    "lotto già acquisito", 0, "lette=0 validate=0 caricate=0 scartate=0");
            }
            finally
            {
                _profilo = null;
                _db.Esegue($"DROP LOGIN [{login}]");
            }
        }

        // Il trigger osserva il chiamante della scrittura reale. La sola verifica
        // dell'INI o una SELECT nella sessione del runner non dimostrano l'identità.
        private void VerificaIdentita(string login, bool integrata)
        {
            string metodi = integrata ? "N'NTLM', N'KERBEROS', N'NEGOTIATE'" : "N'SQL'";
            _db.Esegue($@"CREATE OR ALTER TRIGGER tari_utenti_sepi.verifica_identita
                ON {RegistroSql} AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    DECLARE @utente sysname = N'{login.Replace("'", "''")}';
                    IF ({PrivilegiApplicativi}) <> 1 OR
                       ISNULL(CONVERT(nvarchar(40), CONNECTIONPROPERTY('auth_scheme')), N'') NOT IN ({metodi})
                        THROW 51010, 'Identita o privilegi inattesi', 1;
                END");
        }

        private void VerificaRotazione(ProfiloWindows profilo)
        {
            VerificaIdentita(_db.Utente, integrata: false);
            Carica("P1.05 - Login SQL prima del rinnovo", "20260701", "A", 3, 1);
            string originale = Path.Combine(_cartella, "test.dpapi");
            byte[] precedente = File.ReadAllBytes(originale);
            _nuovaPassword = DatabaseDiProva.GeneraPassword();
            Console.WriteLine("[TEST] P1.05 - Preparazione del nuovo file nel profilo Windows");
            profilo.ProteggePasswordSql(_cartella, _nuovaPassword);
            Console.WriteLine("[TEST] P1.05 - Rinnovo del login SQL temporaneo");
            _db.Esegue($"ALTER LOGIN [{_db.Utente}] WITH PASSWORD = N'{_nuovaPassword}'");
            RifiutaConnessione("Credenziale SQL precedente", "20260702", "B", "credenziali non valide");

            string nuova = Path.Combine("segreti", "nuova.dpapi");
            string file = Path.Combine(_cartella, nuova);
            if (!File.ReadAllBytes(originale).SequenceEqual(precedente))
                throw new InvalidDataException("Credenziale precedente sovrascritta.");
            File.WriteAllText(Ini, File.ReadAllText(Ini).Replace("test.dpapi", nuova));

            // Il runner ha accesso ai byte, ma non al segreto del nuovo profilo.
            // Escludere che il rifiuto dipenda semplicemente dai permessi sul file.
            byte[] protetta = File.ReadAllBytes(file);
            try
            {
                byte[] dati = ProtectedData.Unprotect(protetta, null, DataProtectionScope.CurrentUser);
                Array.Clear(dati, 0, dati.Length);
                throw new InvalidDataException("Credenziale leggibile da un altro profilo Windows.");
            }
            catch (CryptographicException) { }
            const string indisponibile = "credenziale DPAPI non disponibile o non valida per il profilo Windows";
            RifiutaConnessione("File DPAPI valido di un altro profilo", "20260702", "B", indisponibile);

            _profilo = profilo;
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
                RifiutaConnessione("File DPAPI bloccato nel profilo corretto", "20260702", "B", indisponibile);
            Carica("P1.05 - Stesso lotto con il nuovo file e il profilo corretto", "20260702", "B", 3, 2);
            File.Delete(originale);
        }

        private void VerificaCertificato(string sql, string windows)
        {
            // Si opera esclusivamente sul certificato pubblico della singola VM,
            // identificato dall'impronta trasmessa dal passo di installazione.
            string file = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "SEPITEST.cer");
            using var certificato = new X509Certificate2(file);
            using var radici = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            radici.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
            if (certificato.Thumbprint != Environment.GetEnvironmentVariable("SEPITEST_TLS") ||
                !radici.Certificates.Contains(certificato))
                throw new InvalidDataException("Certificato temporaneo SEPITEST non identificato.");

            // La connessione amministrativa già aperta confronta le tabelle.
            // Ogni processo ETL deve invece negoziare una nuova sessione.
            radici.Remove(certificato);
            try
            {
                const string catena = "errore SQL -2146893019"; // SEC_E_UNTRUSTED_ROOT
                RifiutaConnessione("SQL con certificato non attendibile", "20260703", "C", catena);
                File.WriteAllText(Ini, windows);
                RifiutaConnessione("Windows con certificato non attendibile", "20260703", "C", catena);
            }
            finally
            {
                radici.Add(certificato);
                File.WriteAllText(Ini, sql);
            }
        }

        private void RifiutaConnessione(string caso, string lotto, string prefisso, string motivo)
        {
            VerificaInvarianza("P1.05 - " + caso, lotto, Csv(prefisso, 3), motivo,
                riepilogo: "categoria=Connessione lette=0 validate=0 caricate=0 scartate=0", correggere: true);
        }

        private void VerificaDiniego(string login, string oggetto, string lotto,
            string prefisso, string motivo, string intervento = "P1.05")
        {
            _db.Esegue($"DENY EXECUTE ON {oggetto} TO [{login}]");
            try
            {
                VerificaInvarianza(intervento + " - Diniego di EXECUTE su " + oggetto, lotto, Csv(prefisso, 3), motivo,
                    riepilogo: "categoria=Autorizzazione lette=3 validate=3 caricate=0 scartate=0", correggere: true);
            }
            finally
            {
                // Il solo REVOKE del DENY fa tornare effettivo il permesso del ruolo.
                _db.Esegue($"REVOKE EXECUTE ON {oggetto} FROM [{login}]");
            }
            VerificaRilascio();
        }
    }
}
