using System;

namespace ETL.TariUtentiSepi.Classi
{
    internal static class RegolePubblicazione
    {
        internal static void VerificaRiduzioneCardinalita(int attuale, int precedente, decimal soglia)
        {
            if (attuale <= 0 || precedente <= 0 || soglia < 0m || soglia > 100m)
                throw new ErroreProcedura("parametri non validi per il controllo della cardinalità");

            // Il confronto tramite prodotti evita arrotondamenti e divisioni per zero.
            if (attuale < precedente && (precedente - attuale) * 100m > precedente * soglia)
                throw new ErroreProcedura(
                    $"riduzione di cardinalità oltre la soglia configurata: precedente={precedente}, attuale={attuale}, soglia={soglia}%");
        }

        internal static (string Messaggio, int? Caricate, Recupero Azione) ValutaPubblicazione((string Lotto, Guid Id, int Attese) tentativo,
            long presenti, (string Lotto, int? Righe) ultimo, (bool Presente, Guid? Id, int? Righe) registro)
        {
            const string incerto = "esito incerto, verificare manualmente prima di riprovare";
            bool snapshotCoerente = ultimo.Lotto == null
                ? presenti == 0
                : presenti > 0 && ultimo.Righe == presenti;
            if (!snapshotCoerente)
                return ($"{incerto} - UTENTI e registro incoerenti", null, Recupero.Verificare);

            int confronto = string.CompareOrdinal(ultimo.Lotto, tentativo.Lotto);
            if ((confronto < 0 && registro.Presente) ||
                (confronto == 0 && (!registro.Presente || registro.Righe != ultimo.Righe)))
                return ($"{incerto} - registro incoerente", null, Recupero.Verificare);

            bool superato = confronto > 0;
            if (!registro.Presente)
                return superato
                    ? ("lotto assente e superato da un lotto successivo, non ripetere", 0, Recupero.NonRipetere)
                    : ("lotto assente dopo la riconnessione, ripetizione consentita", 0, Recupero.Riprovare);

            if (registro.Id != tentativo.Id || registro.Righe != tentativo.Attese)
                return ($"{incerto} - identificativo o cardinalità del lotto non corrispondenti", null, Recupero.Verificare);

            return superato
                ? ("commit confermato dopo la riconnessione, snapshot già superato, non ripetere", tentativo.Attese, Recupero.NonRipetere)
                : ($"commit confermato dopo la riconnessione, righe riconciliate={tentativo.Attese}, non ripetere", tentativo.Attese, Recupero.NonRipetere);
        }
    }
}
