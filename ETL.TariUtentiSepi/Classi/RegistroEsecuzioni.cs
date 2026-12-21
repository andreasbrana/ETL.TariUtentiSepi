using System;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ETL.TariUtentiSepi.Classi
{
    // Ogni chiamata ha una connessione breve, senza arruolamento nella transazione dati.
    internal sealed class RegistroSql
    {
        private readonly AccessoDatabase _accesso;

        public RegistroSql(AccessoDatabase accesso) => _accesso = accesso;

        public void Salva(string scheda)
        {
            using var connessione = _accesso.ApreConnessione("registro_esecuzioni_connessione");
            using var comando = new ProcedureSql(_accesso.Schema, connessione).Comando("RegistraEsecuzione");
            comando.CommandTimeout = 5;
            comando.Parameters.Add("@scheda", SqlDbType.NVarChar, -1).Value = scheda;
            var tempo = Stopwatch.StartNew();
            try
            {
                if (comando.ExecuteScalar() is not 1)
                    throw new ErroreProcedura("scrittura del registro esecuzioni non confermata");
            }
            catch (Exception errore) when (ErroreProcedura.TimeoutScaduto(errore))
            {
                throw ErroreProcedura.PerTimeout("registro_esecuzioni", comando.CommandTimeout, tempo, errore);
            }
        }
    }

    internal sealed class RegistroEsecuzioni
    {
        private readonly Esecuzione _tentativo;
        private readonly bool _pianificata;
        private readonly string _ini;
        private Action<string> _salva;

        public RegistroEsecuzioni(Esecuzione tentativo, bool pianificata, string ini)
        {
            _tentativo = tentativo;
            _pianificata = pianificata;
            _ini = ini;
        }

        public void Avvia(Action<string> salva)
        {
            _salva = salva;
            Avanzamento();
        }

        public void Avanzamento() => Scrivi(null);

        public void Concludi(EsitoImportazione esito) => Scrivi(0, esito);

        private void Scrivi(int? codice, EsitoImportazione? esito = null)
        {
            try
            {
                _salva(Scheda(codice, esito));
            }
            catch (Exception errore)
            {
                // Anche in caso di risposta persa non ritentare la stessa scrittura.
                _salva = null;
                _tentativo.Fase = Fase.RegistroEsecuzioni;
                throw new ErroreProcedura($"registro esecuzioni non confermato ({ErroreProcedura.Descrive(errore)})", errore);
            }
        }

        // Il primo errore conserva categoria, conteggi ed evidenza anche in caso di doppio guasto.
        public string Fallimento(EsitoImportazione? esito, string categoria, Recupero recupero)
        {
            try
            {
                string scheda = Scheda(1, esito, categoria, recupero);
                if (_salva != null)
                {
                    try
                    {
                        _salva(scheda);
                        return "";
                    }
                    catch (Exception errore)
                    {
                        _tentativo.Annota("RegistroEsecuzioni", errore);
                    }
                }
                Conserva(scheda);
                return " - esito locale da recuperare nel registro esecuzioni";
            }
            catch (Exception errore)
            {
                _tentativo.Annota("AppoggioLocale", errore);
                return " - registro esecuzioni e appoggio locale non confermati";
            }
        }

        // Lista chiusa di metadati. Non serializzare Esecuzione, log, eccezioni o nomi dei file.
        private string Scheda(int? codice, EsitoImportazione? esito, string categoria = null, Recupero? recupero = null)
        {
            static string Utc(DateTime istante) => istante.ToString("O", CultureInfo.InvariantCulture);
            var e = _tentativo;
            string evidenza = e.Caricate switch
            {
                null => "Incerta",
                > 0 => "Confermata",
                _ when esito == EsitoImportazione.GiaAcquisito => "GiaAcquisito",
                _ => "NonPubblicata"
            };
            return new JavaScriptSerializer().Serialize(new
            {
                id_esecuzione = e.Id.ToString("D"),
                modalita = _pianificata ? "Pianificata" : "Manuale",
                avvio_utc = Utc(e.AvvioUtc),
                lotto = e.Lotto,
                fase = codice == 0 ? "Fine" : e.Fase.ToString(),
                lette = e.Lette,
                validate = e.Validate,
                caricate = codice.HasValue ? e.Caricate : null,
                evidenza = codice.HasValue ? evidenza : null,
                codice,
                categoria,
                recupero = (recupero ?? e.RecuperoLotto)?.ToString(),
                fine_utc = codice.HasValue ? Utc(DateTime.UtcNow) : null,
                durata_ms = e.DurataMs
            });
        }

        private void Conserva(string scheda)
        {
            string radice = _ini == null ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(Path.GetFullPath(_ini));
            string cartella = Directory.CreateDirectory(Path.Combine(radice, "EsecuzioniDaRecuperare")).FullName;
            string file = Path.Combine(cartella, $"{_tentativo.Id:D}.json");
            // Solo il file rinominato è completo. Nessuna sovrascrittura o cancellazione.
            using (var flusso = new FileStream(file + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] dati = Encoding.UTF8.GetBytes(scheda);
                flusso.Write(dati, 0, dati.Length);
                flusso.Flush(true);
            }
            File.Move(file + ".tmp", file);
        }
    }
}
