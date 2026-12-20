using System;
using System.IO;

namespace ETL.TariUtentiSepi.Classi
{
    internal enum EsitoImportazione { Importato, GiaAcquisito }

    internal interface ISorgenteSepi
    {
        string Seleziona(out string nomeFile);
        LottoValidato Acquisisci(string lotto, Func<TextReader, RigheTrasformate> trasforma);
    }

    internal interface ISessionePubblicazione : IDisposable
    {
        void Apri();
        bool GiaAcquisito(string lotto);
        (EsitoImportazione Esito, int Cardinalita) Pubblica(LottoValidato lotto);
    }

    internal interface IEventiEsecuzione
    {
        void Registra(string messaggio);
    }
}
