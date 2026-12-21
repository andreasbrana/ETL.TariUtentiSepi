using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ETL.TariUtentiSepi.Classi
{
    internal enum Fase
    {
        Argomenti, Configurazione, Log, Connessione, Ricerca, Registro, Lettura,
        Validazione, IntegritaSorgente, Concorrenza, Caricamento, Integrita, Commit, Rollback, Rilascio, RegistroEsecuzioni
    }

    internal enum Recupero { Correggere, Riprovare, Verificare, NonRipetere }

    /// <summary>Stato di un solo lancio. Nessun dato del contribuente né riferimento al CSV in memoria.</summary>
    internal sealed class Esecuzione
    {
        private readonly Stopwatch _tempo = Stopwatch.StartNew();
        public Guid Id { get; } = Guid.NewGuid();
        public DateTime AvvioUtc { get; } = DateTime.UtcNow;
        public long DurataMs => _tempo.ElapsedMilliseconds;
        public Fase Fase { get; set; }
        public long Lette { get; set; }
        public long Validate { get; set; }
        // Zero prima della pubblicazione. Null se non se ne può accertare l'esito.
        public int? Caricate { get; set; } = 0;
        public Recupero? RecuperoLotto { get; set; }
        public string ErroriSecondari { get; private set; }
        public string Lotto { get; private set; }
        public bool? ConManifest { get; set; }
        public long? PreparazioneMs { get; set; }
        public long? CopiaMs { get; set; }
        private string _file;

        // Un tentativo di rilettura invalida anche un risultato precedente già consegnato.
        public int Lettura { get; private set; }

        public void IniziaLettura()
        {
            Lettura++;
            Lette = Validate = 0;
            ConManifest = null;
            Fase = Fase.Lettura;
        }

        public void Seleziona(string lotto, string nomeFile)
        {
            Lotto = lotto;
            // Ammettere solo nomi tecnici. Prefissi e suffissi liberi possono contenere dati personali.
            const string parti = @"(?:test|sepi|tari|utenti|utenze|aggiornamento|[-_.])*";
            if (Regex.IsMatch(nomeFile, @"\A" + parti + @"[0-9]{8}" + parti + @"\.csv\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                _file = "file=" + nomeFile;
                return;
            }

            using var sha = SHA256.Create();
            _file = "file_sha256=" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(nomeFile))).Replace("-", "");
        }

        public string Contesto => $"esecuzione={Id:D} durata_ms={DurataMs}" +
            (Lotto == null ? "" : $" lotto={Lotto} {_file}") +
            (ConManifest switch { true => " controllo=manifest", false => " controllo=solo_csv", null => "" }) +
            (PreparazioneMs.HasValue ? $" preparazione_ms={PreparazioneMs}" : "") +
            (CopiaMs.HasValue ? $" copia_ms={CopiaMs}" : "");

        // Classificare dalla fase e dai codici del provider senza interpretare il testo diagnostico.
        public string Categoria(Exception errore)
        {
            if (Fase == Fase.Validazione && errore is IOException)
                return nameof(Fase.Lettura);
            if (Fase is not (Fase.Commit or Fase.Rollback))
            {
                for (Exception causa = errore; causa != null; causa = causa.InnerException)
                    if (ErroreSql.Autorizzazione(causa))
                        return "Autorizzazione";
            }
            return Fase.ToString();
        }

        // Solo contesto tecnico e descrizioni filtrate, mai il messaggio grezzo del provider.
        public void Annota(string operazione, Exception errore) =>
            ErroriSecondari += $" - secondario={operazione} ({ErroreProcedura.Descrive(errore)})";

        // Un Dispose in un normale using può sostituire l'eccezione che ha interrotto il lavoro.
        public void Rilascia(IDisposable risorsa, string operazione, bool erroreInCorso)
        {
            try
            {
                risorsa?.Dispose();
            }
            catch (Exception errore)
            {
                if (!erroreInCorso)
                {
                    Fase = Fase.Rilascio;
                    throw new ErroreProcedura($"{operazione} non riuscito ({ErroreProcedura.Descrive(errore)})", errore);
                }
                Annota(operazione, errore);
            }
        }

        public Recupero DecideRecupero(Exception errore)
        {
            // Le evidenze sulla pubblicazione prevalgono su qualsiasi guasto successivo.
            if (Caricate == null)
                return Recupero.Verificare;
            if (Caricate > 0)
                return Recupero.NonRipetere;
            if (RecuperoLotto.HasValue)
                return RecuperoLotto.Value;
            if ((Fase is Fase.Connessione or Fase.RegistroEsecuzioni or Fase.Concorrenza or Fase.Caricamento) &&
                ErroreProcedura.TimeoutScaduto(errore))
                return Recupero.Riprovare;
            return Recupero.Correggere;
        }

        // Il primo record non valido interrompe la lettura. Non si scartano le righe valide in caso di rollback.
        public string Conteggi => $"lette={Lette} validate={Validate} caricate={Caricate?.ToString() ?? "incerto"} scartate={Lette - Validate}";
    }
}
