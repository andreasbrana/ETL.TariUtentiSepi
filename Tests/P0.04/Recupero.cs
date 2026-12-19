using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ETL.TariUtentiSepi.Classi;

namespace ETL.TariUtentiSepi.Tests
{
    internal static partial class Program
    {
        private static IEnumerable<(string Nome, Action<Prova> Esegue)> ProveRecupero()
        {
            const string registro = "connessione registro-" + Ultimo;
            const string lettura = registro + " utenze-" + Ultimo + " lettura";
            const string scrittura = lettura + " scrittura rilascio";
            static void RilascioFallito() => throw new IOException(Riservato);
            static void Richiede(Prova p, params string[] dettagli)
            {
                foreach (string dettaglio in dettagli)
                    VerificaCondizione(p.Stderr.Contains(dettaglio), "manca su stderr " + dettaglio);
            }

            foreach (string avvio in new[] { "-a", "-a -p" })
            {
                yield return ($"P1.02 {avvio}, errore di registro seguito da rilascio fallito", p =>
                {
                    p.CreaLotti();
                    p.Db.VerificaRegistro = () => throw new InvalidOperationException(Riservato);
                    p.Db.Rilascio = RilascioFallito;
                    p.Verifica(1, registro + " rilascio", "InvalidOperationException", avvio);
                    Richiede(p, "secondario=RilascioDatabase (errore imprevisto (IOException))",
                        "categoria=Registro lette=0 validate=0 caricate=0 scartate=0", "recupero=Correggere");
                });

                yield return ($"P1.02 {avvio}, errori di lettura, rilascio e log", p =>
                {
                    p.CreaLotti();
                    p.Db.Lettura = () => throw new UnauthorizedAccessException(Riservato);
                    p.Db.Rilascio = () => { p.BloccaLog(); RilascioFallito(); };
                    p.Verifica(1, lettura + " rilascio", "UnauthorizedAccessException", avvio, logAtteso: false);
                    Richiede(p, "secondario=RilascioDatabase", "secondario=Log", "recupero=Correggere",
                        "categoria=Lettura lette=0 validate=0 caricate=0 scartate=0");
                });

                yield return ($"P1.02 {avvio}, scadenza in copia seguita da rilascio fallito", p =>
                {
                    p.CreaLotti();
                    p.Db.Scrittura = () => throw ErroreProcedura.PerTimeout("copia", 4, Stopwatch.StartNew());
                    p.Db.Rilascio = RilascioFallito;
                    p.Verifica(1, scrittura, "timeout operazione=copia limite_s=4", avvio);
                    Richiede(p, "secondario=RilascioDatabase", "recupero=Riprovare",
                        "categoria=Caricamento lette=3 validate=3 caricate=0 scartate=0");
                });

                yield return ($"P1.02 {avvio}, log indisponibile dopo il commit", p =>
                {
                    p.CreaLotti();
                    p.Db.Rilascio = p.BloccaLog;
                    p.Verifica(1, scrittura, "scrittura del file di log non riuscita", avvio, logAtteso: false);
                    Richiede(p, "commit già confermato per il lotto " + Ultimo, "recupero=NonRipetere",
                        "categoria=Log lette=3 validate=3 caricate=3 scartate=0");
                });

                yield return ($"P1.02 {avvio}, commit confermato seguito da errori di rilascio e log", p =>
                {
                    p.CreaLotti();
                    p.Db.Rilascio = () => { p.BloccaLog(); RilascioFallito(); };
                    p.Verifica(1, scrittura, "commit già confermato", avvio, logAtteso: false);
                    Richiede(p, "categoria=Rilascio lette=3 validate=3 caricate=3 scartate=0",
                        "secondario=Log", "recupero=NonRipetere", "IOException");
                });

                yield return ($"P1.02 {avvio}, rilascio fallito dopo il riconoscimento del duplicato", p =>
                {
                    p.CreaLotti();
                    p.Db.Acquisito = true;
                    p.Db.Rilascio = RilascioFallito;
                    p.Verifica(1, registro + " rilascio", "lotto già acquisito", avvio);
                    Richiede(p, "recupero=NonRipetere", "categoria=Rilascio lette=0 validate=0 caricate=0 scartate=0");
                });

                yield return ($"P1.02 {avvio}, una scadenza secondaria non autorizza il rilancio", p =>
                {
                    p.CreaLotti();
                    p.Db.Scrittura = () => throw new InvalidOperationException(Riservato);
                    p.Db.Rilascio = () => throw new TimeoutException(Riservato);
                    p.Verifica(1, scrittura, "InvalidOperationException", avvio);
                    Richiede(p, "secondario=RilascioDatabase", "TimeoutException", "recupero=Correggere");
                });
            }
        }
    }
}
