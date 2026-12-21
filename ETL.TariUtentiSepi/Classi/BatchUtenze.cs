using System;
using System.Data;
using System.Globalization;
using System.Text;
using System.Web;

namespace ETL.TariUtentiSepi.Classi
{
    // Il parametro nvarchar(max) non richiede REFERENCES su un tipo tabellare.
    // Un solo batch in memoria oltre alla tabella già validata.
    internal sealed class BatchUtenze
    {
        private const int Dimensione = 10000;
        // Ordine interno di CaricaStaging ($[0] ... $[29]), indipendente
        // dall'ordine delle colonne nel CSV e dal loro ordine fisico in SQL.
        private static readonly string[] Mappa =
        {
            "Codice soggetto",
            "Cognome/Denominazione",
            "Nome",
            "Codice Fiscale",
            "Partita IVA",
            "Indirizzo residenza",
            "Comune residenza",
            "CAP residenza",
            "Provincia residenza",
            "U.I.",
            "Specie",
            "Denominazione via",
            "Civico",
            "Bis",
            "CAP U.I.",
            "Domestica/Non domestica",
            "Data inizio occupazione",
            "Data fine occupazione",
            "Codice tessera",
            "Tessera piattaforma",
            "Codice via",
            "Categoria",
            "SubCategoria",
            "Descrizione categoria",
            "Foglio",
            "Numero",
            "Subalterno",
            "NCF",
            "Fonte aggiornamento NCF",
            "Superficie",
        };

        private int _progressivo;
        private readonly IDataReader _righe;
        private readonly int[] _indici = new int[Mappa.Length];

        public BatchUtenze(IDataReader righe)
        {
            _righe = righe;
            if (righe.FieldCount != Mappa.Length)
                throw new ErroreProcedura("numero di colonne incompatibile con la mappa SQL");
            for (int i = 0; i < Mappa.Length; i++)
                _indici[i] = righe.GetOrdinal(Mappa[i]);
        }

        public string Prossimo()
        {
            if (!_righe.Read())
                return null;

            var testo = new StringBuilder("[");
            int numero = 0;
            do
            {
                if (numero++ > 0) testo.Append(',');
                testo.Append('[');
                for (int i = 0; i < Mappa.Length; i++)
                {
                    if (i > 0) testo.Append(',');
                    object valore = _righe.GetValue(_indici[i]);
                    switch (valore)
                    {
                        case DBNull: testo.Append("null"); break;
                        case string s: testo.Append('"').Append(HttpUtility.JavaScriptStringEncode(s)).Append('"'); break;
                        case DateTime data: testo.Append('"').Append(data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('"'); break;
                        case short n: testo.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                        case decimal d: testo.Append(d.ToString(CultureInfo.InvariantCulture)); break;
                        default: throw new ErroreProcedura("tipo di dato incompatibile con la mappa SQL");
                    }
                }
                // Posizione nel lotto ($[30]), indipendente dall'ordine fisico in SQL.
                testo.Append(',').Append((++_progressivo).ToString(CultureInfo.InvariantCulture)).Append(']');
            } while (numero < Dimensione && _righe.Read());
            return testo.Append(']').ToString();
        }
    }
}
