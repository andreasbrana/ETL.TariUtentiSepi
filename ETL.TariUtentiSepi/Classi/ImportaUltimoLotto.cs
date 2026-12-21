using System;

namespace ETL.TariUtentiSepi.Classi
{
    internal sealed class ImportaUltimoLotto
    {
        private readonly ISessionePubblicazione _sessione;
        private readonly ISorgenteSepi _sorgente;
        private readonly IEventiEsecuzione _log;
        private readonly Esecuzione _esecuzione;
        private readonly Action _avanzamento;

        public ImportaUltimoLotto(ISessionePubblicazione sessione, ISorgenteSepi sorgente,
            IEventiEsecuzione log, Esecuzione esecuzione, Action avanzamento)
        {
            _sessione = sessione;
            _sorgente = sorgente;
            _log = log;
            _esecuzione = esecuzione;
            _avanzamento = avanzamento;
        }

        public (EsitoImportazione Esito, string Lotto, int Cardinalita) Esegui(char separatore, bool terminale)
        {
            Esecuzione esecuzione = _esecuzione;
            _log.Registra("ricerca aggiornamento");
            esecuzione.Fase = Fase.Ricerca;
            string lotto = _sorgente.Seleziona(out string nomeFile);
            if (lotto == null)
                throw new ErroreProcedura("nessun aggiornamento disponibile");

            esecuzione.Seleziona(lotto, nomeFile);
            _log.Registra($"verifica registro aggiornamenti - {lotto}");
            esecuzione.Fase = Fase.Registro;
            _avanzamento();
            if (_sessione.GiaAcquisito(lotto))
                return (EsitoImportazione.GiaAcquisito, lotto, 0);

            _log.Registra($"INIZIO AGGIORNAMENTO - {lotto}");
            _log.Registra("inizio lettura utenze");
            esecuzione.Fase = Fase.Lettura;
            LottoValidato dati = _sorgente.Acquisisci(lotto, lettore =>
                TrasformatoreSepi.Leggi(lettore, separatore, terminale, esecuzione));
            _log.Registra(esecuzione.ConManifest switch
            {
                true => "fine lettura utenze - dimensione, SHA-256 e conteggio verificati",
                false => "fine lettura utenze - AVVISO solo_csv, garanzie ridotte, completezza non verificabile",
                null => "fine lettura utenze"
            });

            _log.Registra("inizio scrittura utenze");
            esecuzione.Fase = Fase.Caricamento;
            _avanzamento(); // Obbligatorio prima di aprire la transazione di pubblicazione.
            var risultato = _sessione.Pubblica(dati);
            return (risultato.Esito, lotto, risultato.Cardinalita);
        }
    }
}
