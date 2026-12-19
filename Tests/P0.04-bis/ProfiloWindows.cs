using System;
using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.IO;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace ETL.TariUtentiSepi.Tests
{
    // Account locale standard, unicamente sulla VM effimera del collaudo.
    internal sealed class ProfiloWindows : IDisposable
    {
        private readonly string _nome = "SEPi" + Guid.NewGuid().ToString("N").Substring(0, 12);
        private readonly string _password = DatabaseDiProva.GeneraPassword();
        private readonly SecureString _segreto = new();
        private readonly PrincipalContext _macchina = new(ContextType.Machine);
        private readonly UserPrincipal _account;
        public string Login => Environment.MachineName + "\\" + _nome;

        public ProfiloWindows(string cartella)
        {
            foreach (char c in _password)
                _segreto.AppendChar(c);
            _segreto.MakeReadOnly();
            _account = new UserPrincipal(_macchina, _nome, _password, true);
            _account.Save();
            try
            {
                var utenti = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
                using var gruppo = GroupPrincipal.FindByIdentity(_macchina, IdentityType.Sid, utenti.Value);
                if (!gruppo.Members.Contains(_account))
                {
                    gruppo.Members.Add(_account);
                    gruppo.Save();
                }
                Concede(cartella, FileSystemRights.ReadAndExecute);
                Concede(Directory.CreateDirectory(Path.Combine(cartella, "segreti")).FullName, FileSystemRights.Modify);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Concede(string percorso, FileSystemRights diritti)
        {
            DirectorySecurity accesso = Directory.GetAccessControl(percorso);
            accesso.AddAccessRule(new FileSystemAccessRule(_account.Sid, diritti,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(percorso, accesso);
        }

        public bool ContieneCredenziali(string testo) =>
            testo.IndexOf(_nome, StringComparison.OrdinalIgnoreCase) >= 0 || testo.Contains(_password);

        public void PreparaAvvio(ProcessStartInfo avvio, string log = null)
        {
            avvio.UserName = _nome;
            avvio.Domain = Environment.MachineName;
            avvio.Password = _segreto;
            avvio.LoadUserProfile = true;
            if (log == null)
                return;
            // Solo il file di log richiede scrittura nella cartella dell'eseguibile.
            using (File.Open(log, FileMode.OpenOrCreate, FileAccess.Write)) { }
            FileSecurity accesso = File.GetAccessControl(log);
            accesso.AddAccessRule(new FileSystemAccessRule(_account.Sid, FileSystemRights.Write, AccessControlType.Allow));
            File.SetAccessControl(log, accesso);
        }

        public void ProteggePasswordSql(string cartella, string password)
        {
            // Si esercita lo script distribuito. Il segreto di prova passa sullo
            // standard input del figlio, mai fra gli argomenti o nell'ambiente.
            const string script = "Proteggi-PasswordSql.ps1";
            File.Copy(Path.Combine("Strumenti", script), Path.Combine(cartella, script));
            // Windows PowerShell è disponibile anche per il profilo appena creato.
            // Conservare solo lo stato della fase, senza esportare messaggi del provider.
            const string comando = @"
                $ErrorActionPreference = 'Stop'
                $ProgressPreference = 'SilentlyContinue'
                $fase = 11
                try {
                    Set-Location -LiteralPath ([Environment]::CurrentDirectory)
                    $lettore = [IO.StreamReader]::new([Console]::OpenStandardInput(), [Text.Encoding]::Unicode)
                    $segreto = [Security.SecureString]::new()
                    $fase = 12
                    while (($c = $lettore.Read()) -ge 0) { $segreto.AppendChar([char]$c) }
                    $segreto.MakeReadOnly()
                    $fase = 13
                    & .\Proteggi-PasswordSql.ps1 -Percorso .\segreti\nuova.dpapi -Password $segreto
                } catch [UnauthorizedAccessException] { exit 21 }
                  catch [Security.Cryptography.CryptographicException] { exit 22 }
                  catch [IO.IOException] { exit 23 }
                  catch { exit $fase }
                  finally {
                    if ($lettore) { $lettore.Dispose() }
                    if ($segreto) { $segreto.Dispose() }
                }";
            var avvio = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
                "WindowsPowerShell", "v1.0", "powershell.exe"),
                "-NoLogo -NoProfile -NonInteractive -Command \"" + comando + "\"")
            {
                WorkingDirectory = cartella, UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            PreparaAvvio(avvio);
            using var processo = Process.Start(avvio);
            var uscita = processo.StandardOutput.ReadToEndAsync();
            var errori = processo.StandardError.ReadToEndAsync();
            byte[] dati = Encoding.Unicode.GetBytes(password);
            try
            {
                processo.StandardInput.BaseStream.Write(dati, 0, dati.Length);
            }
            finally
            {
                Array.Clear(dati, 0, dati.Length);
                processo.StandardInput.Close();
            }
            if (!processo.WaitForExit(30000))
            {
                processo.Kill();
                processo.WaitForExit();
                throw new InvalidDataException("Timeout del provisioning DPAPI.");
            }
            if (processo.ExitCode != 0)
                throw new InvalidDataException($"Preparazione DPAPI fallita, codice {processo.ExitCode}.");
            if (!string.IsNullOrWhiteSpace(uscita.Result) || !string.IsNullOrWhiteSpace(errori.Result))
                throw new InvalidDataException("Output inatteso durante la preparazione DPAPI.");
        }

        public void Dispose()
        {
            try { _account.Delete(); }
            finally
            {
                _account.Dispose();
                _macchina.Dispose();
                _segreto.Dispose();
            }
        }
    }
}
