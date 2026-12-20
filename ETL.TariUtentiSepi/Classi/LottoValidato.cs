using System;
using System.Data;

namespace ETL.TariUtentiSepi.Classi
{
    // Un risultato completo, vincolato al tentativo e alla specifica lettura.
    internal sealed class LottoValidato
    {
        private readonly RigheTrasformate _righe;
        private readonly Action _ricontrolla;
        private bool _usato;
        public string Lotto { get; }
        public int Conteggio => _righe.Conteggio;

        internal LottoValidato(string lotto, RigheTrasformate righe, Action ricontrolla)
        {
            Lotto = lotto;
            _righe = righe ?? throw new ArgumentNullException(nameof(righe));
            _ricontrolla = ricontrolla ?? throw new ArgumentNullException(nameof(ricontrolla));
        }

        public void IniziaPubblicazione(Esecuzione tentativo)
        {
            _righe.Verifica(tentativo);
            if (_usato || Lotto != tentativo.Lotto || string.IsNullOrEmpty(Lotto))
                throw new ErroreProcedura("lotto non disponibile per questo tentativo");
            _usato = true;
        }

        public void RicontrollaConsegna() => _ricontrolla();
        public IDataReader ApriRighe() => _righe.Apri();
    }
}
