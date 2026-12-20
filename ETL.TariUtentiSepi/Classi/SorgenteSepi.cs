using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace ETL.TariUtentiSepi.Classi
{
    internal sealed class SorgenteSepi : ISorgenteSepi
    {
        private readonly IOpzioniSorgente _opzioni;
        private readonly Esecuzione _esecuzione;

        public SorgenteSepi(IOpzioniSorgente opzioni, Esecuzione esecuzione)
        {
            _opzioni = opzioni;
            _esecuzione = esecuzione;
        }

        public string Seleziona(out string nomeFile)
        {
            string prefisso = _opzioni.PrefissoFilesAggiornamento;
            string coda = _opzioni.SuffissoFilesAggiornamento + _opzioni.EstensioneFilesAggiornamento;
            const string formato = "yyyyMMdd";
            string ultimo = null;
            nomeFile = null;

            // Un'unica scansione completa. Se l'enumerazione fallisce, non usare
            // il risultato parziale e non confondere l'errore con una cartella vuota.
            try
            {
                foreach (string file in Directory.EnumerateFiles(_opzioni.PercorsoFilesAggiornamento, prefisso + "*" + coda))
                {
                    string nome = Path.GetFileName(file);
                    if (nome.Length != prefisso.Length + formato.Length + coda.Length ||
                        !nome.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase) ||
                        !nome.EndsWith(coda, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string data = nome.Substring(prefisso.Length, formato.Length);
                    if (DateTime.TryParseExact(data, formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                        && string.CompareOrdinal(data, ultimo) > 0)
                    {
                        ultimo = data;
                        nomeFile = nome;
                    }
                }
            }
            catch (DirectoryNotFoundException causa)
            {
                throw new ErroreProcedura("cartella aggiornamenti non presente", causa);
            }
            catch (UnauthorizedAccessException causa)
            {
                throw new ErroreProcedura("cartella aggiornamenti non accessibile", causa);
            }
            catch (IOException causa)
            {
                throw new ErroreProcedura("errore di lettura della cartella aggiornamenti", causa);
            }

            return ultimo;
        }

        // La callback consuma il lettore entro la durata dei flussi. Il chiamante
        // riceve il lotto soltanto dopo i controlli finali e la chiusura dei file.
        public LottoValidato Acquisisci(string lotto, Func<TextReader, RigheTrasformate> trasforma)
        {
            _esecuzione.IniziaLettura();
            string fileAggiornamento = Path.Combine(_opzioni.PercorsoFilesAggiornamento,
                $"{_opzioni.PrefissoFilesAggiornamento}{lotto}{_opzioni.SuffissoFilesAggiornamento}{_opzioni.EstensioneFilesAggiornamento}");
            try
            {
                // FileShare.Read consente altre letture, ma su Windows esclude scrittori e sostituzioni.
                using var csv = File.OpenRead(fileAggiornamento);
                _esecuzione.Fase = Fase.IntegritaSorgente;
                if (csv.Length == 0)
                    throw new ErroreProcedura("file CSV vuoto o privo di intestazione");
                int? stabilita = _opzioni.StabilitaSoloCsvSecondi;
                using var controllo = ManifestCsv.Apre(fileAggiornamento, obbligatorio: !stabilita.HasValue);
                _esecuzione.ConManifest = controllo != null;
                var manifest = controllo == null ? null : ManifestCsv.Legge(controllo, lotto);
                long dimensione = csv.Length;
                DateTime modifica = File.GetLastWriteTimeUtc(fileAggiornamento);
                if (manifest != null)
                    manifest.VerificaDimensione(dimensione);
                else if (modifica <= DateTime.FromFileTimeUtc(0) ||
                    DateTime.UtcNow - modifica < TimeSpan.FromSeconds(stabilita.Value))
                    throw new ErroreProcedura("CSV non ancora stabile, riprovare al prossimo avvio");

                using SHA256 sha = manifest == null ? null : SHA256.Create();
                RigheTrasformate righe;
                _esecuzione.Fase = Fase.Lettura;
                using (var lettore = DecodificaCsv.Apri(csv, _opzioni.CodificaCsv, sha))
                {
                    righe = trasforma(lettore);
                    if (lettore.Peek() != -1)
                        throw new ErroreProcedura("lettura CSV incompleta");
                }
                righe.Verifica(_esecuzione);
                _esecuzione.Fase = Fase.IntegritaSorgente;
                if (csv.Position != dimensione || csv.Length != dimensione ||
                    File.GetLastWriteTimeUtc(fileAggiornamento) != modifica)
                    throw new ErroreProcedura("CSV modificato durante la lettura");
                if (manifest != null)
                {
                    manifest.VerificaContenuto(sha.Hash, righe.Conteggio);
                    return new LottoValidato(lotto, righe, () => { });
                }

                VerificaAssenzaManifest(fileAggiornamento);
                return new LottoValidato(lotto, righe,
                    () => RicontrollaSoloCsv(fileAggiornamento, dimensione, modifica));
            }
            catch (IOException causa) when ((causa.HResult & 0xFFFF) is 32 or 33)
            {
                _esecuzione.Fase = Fase.IntegritaSorgente;
                throw new ErroreProcedura("CSV occupato o in scrittura, riprovare al prossimo avvio", causa);
            }
        }

        private static void VerificaAssenzaManifest(string file)
        {
            using var tardivo = ManifestCsv.Apre(file, obbligatorio: false);
            if (tardivo != null)
                throw new ErroreProcedura("manifest arrivato dopo l'inizio della lettura, verificare la consegna e riprovare");
        }

        // Durante l'attesa del blocco SQL il trasferimento può essere ripreso o completato.
        // In solo_csv il primo controllo di stabilità non autorizza a ignorare un manifest tardivo.
        private void RicontrollaSoloCsv(string file, long dimensione, DateTime modifica)
        {
            _esecuzione.Fase = Fase.IntegritaSorgente;
            try
            {
                using var csv = File.OpenRead(file);
                if (csv.Length != dimensione || File.GetLastWriteTimeUtc(file) != modifica)
                    throw new ErroreProcedura("CSV modificato dopo la lettura, verificare la consegna e riprovare");
                VerificaAssenzaManifest(file);
            }
            catch (Exception errore)
            {
                if (errore is IOException or UnauthorizedAccessException)
                    throw new ErroreProcedura("CSV non più disponibile o in scrittura dopo la lettura", errore);
                throw;
            }
        }
    }
}
