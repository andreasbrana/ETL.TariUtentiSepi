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
        private static readonly (string Campo, string NomeSql)[] Mappa =
        {
            ("Codice soggetto", "codice_soggetto"),
            ("Cognome/Denominazione", "cognome_denominazione"),
            ("Nome", "nome"),
            ("Codice Fiscale", "codice_fiscale"),
            ("Partita IVA", "partita_iva"),
            ("Indirizzo residenza", "indirizzo_residenza"),
            ("Comune residenza", "comune_residenza"),
            ("CAP residenza", "cap_residenza"),
            ("Provincia residenza", "provincia_residenza"),
            ("U.I.", "ui"),
            ("Specie", "specie"),
            ("Denominazione via", "denominazione_via"),
            ("Civico", "civico"),
            ("Bis", "bis"),
            ("CAP U.I.", "cap_ui"),
            ("Domestica/Non domestica", "domestica_non_domestica"),
            ("Data inizio occupazione", "data_inizio_occupazione"),
            ("Data fine occupazione", "data_fine_occupazione"),
            ("Codice tessera", "codice_tessera"),
            ("Tessera piattaforma", "tessera_piattaforma"),
            ("Codice via", "codice_via"),
            ("Categoria", "categoria"),
            ("SubCategoria", "sub_categoria"),
            ("Descrizione categoria", "descrizione_categoria"),
            ("Foglio", "foglio"),
            ("Numero", "numero"),
            ("Subalterno", "subalterno"),
            ("NCF", "ncf"),
            ("Fonte aggiornamento NCF", "fonte_aggiornamento_ncf"),
            ("Superficie", "superficie"),
        };

        private readonly IDataReader _righe;
        private readonly int[] _indici = new int[Mappa.Length];

        public BatchUtenze(IDataReader righe)
        {
            _righe = righe;
            if (righe.FieldCount != Mappa.Length)
                throw new ErroreProcedura("numero di colonne incompatibile con la mappa SQL");
            for (int i = 0; i < Mappa.Length; i++)
                _indici[i] = righe.GetOrdinal(Mappa[i].Campo);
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
                testo.Append('{');
                for (int i = 0; i < Mappa.Length; i++)
                {
                    if (i > 0) testo.Append(',');
                    testo.Append('"').Append(Mappa[i].NomeSql).Append("\":");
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
                testo.Append('}');
            } while (numero < Dimensione && _righe.Read());
            return testo.Append(']').ToString();
        }
    }
}
