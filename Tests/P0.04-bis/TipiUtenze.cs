using System.Data.SqlClient;
using System.IO;
using ETL.TariUtentiSepi.Classi;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void PreparaSchemaAlpha4()
        {
            // Ricrea le quattro colonne di alpha.4 solo in questo database effimero.
            _db.Esegue(@"ALTER TABLE tari_utenti_sepi.UTENTI DROP CONSTRAINT
                ck_UTENTI_ncf, ck_UTENTI_superficie, ck_UTENTI_date_occupazione;
                ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN ncf nvarchar(4) NULL;
                ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN superficie nvarchar(16) NULL;
                ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN data_inizio_occupazione nvarchar(16) NULL;
                ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN data_fine_occupazione nvarchar(10) NULL;");
        }

        private void VerificaP009()
        {
            PreparaSchemaAlpha4();
            _db.Esegue(@"INSERT INTO tari_utenti_sepi.UTENTI (codice_soggetto, superficie) VALUES ('STORICO', N',50');
                INSERT INTO tari_utenti_sepi.UTENTI_AGGIORNAMENTI (aggiornamento, cardinalita) VALUES ('20261201', 1);");
            string utenti = _db.Utenti(), registro = _db.Registro();
            string migrazione = File.ReadAllText(Path.Combine("Database", "Migrazioni", "P0.09.sql"));
            VerificaInvarianza("ETL con colonne ancora testuali", "20261202", Csv("B", 4),
                "verificare la migrazione P0.09");

            void RifiutaMigrazione(int atteso)
            {
                try { _db.Esegue(migrazione); }
                catch (SqlException errore) when (errore.Number == atteso) { return; }
                throw new InvalidDataException($"Atteso errore SQL {atteso} durante la migrazione.");
            }

            RifiutaMigrazione(51006);
            if (utenti != _db.Utenti() || registro != _db.Registro() ||
                (int)_db.Valore(@"SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
                    AND user_type_id = TYPE_ID(N'nvarchar')") != 30)
                throw new InvalidDataException("Dati o tipi alterati con tabella popolata.");
            Superato("P0.09 bloccata su UTENTI popolata senza modifiche");

            // Solo la preparazione della prova rimuove la riga sintetica.
            _db.Esegue(@"DELETE FROM tari_utenti_sepi.UTENTI WHERE codice_soggetto = 'STORICO';
                ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN ncf nvarchar(5) NULL;");
            RifiutaMigrazione(51007);
            Superato("P0.09 rifiuta una struttura inattesa");
            _db.Esegue("ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN ncf nvarchar(4) NULL;");
            _db.Esegue(migrazione);
            _db.Esegue(migrazione);
            if (_db.Registro() != registro || (int)_db.Valore("SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI") != 0)
                throw new InvalidDataException("Registro o tabella alterati dalla migrazione su UTENTI vuota.");
            Superato("P0.09 ripetibile a tabella vuota con registro invariato");
            Carica("Copia di valori tipizzati dopo la migrazione P0.09", "20261202", "B", 4, 2);

            // sys.columns esprime in byte la capacità delle colonne nvarchar.
            if ((int)_db.Valore(@"SELECT COUNT(*) FROM sys.columns
                WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
                  AND name IN (N'foglio', N'numero', N'subalterno')
                  AND user_type_id = TYPE_ID(N'nvarchar') AND max_length = 16 AND is_nullable = 1") != 3)
                throw new InvalidDataException("Schema degli identificativi catastali inatteso.");
            Superato("Foglio, numero e subalterno conservano nvarchar(8) NULL");

            if ((int)_db.Valore(@"SELECT COUNT(*) FROM sys.columns
                WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
                  AND name = N'fonte_aggiornamento_ncf' AND user_type_id = TYPE_ID(N'nvarchar')
                  AND max_length = 64 AND is_nullable = 1") != 1)
                throw new InvalidDataException("Schema della fonte di aggiornamento NCF inatteso.");
            Superato("Fonte aggiornamento NCF conserva nvarchar(32) NULL");

            string csv = Csv("C", 4);
            const string esito = "categoria=Validazione lette=2 validate=1 caricate=0 scartate=1";
            void RifiutaSecondaRiga(string caso, string originale, string sostituto, string colonna) =>
                VerificaInvarianza(caso, "20261203", csv.Replace(originale, sostituto), colonna, riepilogo: esito);

            RifiutaSecondaRiga("Data iniziale assente", "29-02-2024;01-03-2024", ";01-03-2024", "'Data inizio occupazione'");
            RifiutaSecondaRiga("Fine precedente all'inizio", "01-03-2024", "28-02-2024", "precedente a");
            RifiutaSecondaRiga("NCF fuori intervallo", ";0000;", ";32768;", "'NCF'");
            RifiutaSecondaRiga("Migliaia irregolari", ";0,00;", ";12.34,56;", "'Superficie'");
            RifiutaSecondaRiga("Superficie con arrotondamento", ";0,00;", ";0,005;", "'Superficie'");
            RifiutaSecondaRiga("Foglio oltre il limite dopo la normalizzazione", ";0000,00;",
                "; 00AB1234567,00 ;", "'Foglio' supera la lunghezza massima 8");
            RifiutaSecondaRiga("Fonte aggiornamento NCF oltre il limite dopo la normalizzazione",
                "; 00DA  ANAGRAFE,00 ;", "; 00" + Riservato.PadRight(33, 'A') + ",00 ;",
                "'Fonte aggiornamento NCF' supera la lunghezza massima 32");

            // P1.01-bis. Rifiutare l'intero lotto senza modificare lo snapshot già pubblicato.
            RifiutaSecondaRiga("Data iniziale con barre", "29-02-2024;01-03-2024", "29/02/2024;01-03-2024",
                "'Data inizio occupazione' richiede una data valida gg-MM-aaaa");
            RifiutaSecondaRiga("Data finale con barre", "01-03-2024", "01/03/2024",
                "'Data fine occupazione' richiede una data valida gg-MM-aaaa");
            RifiutaSecondaRiga("Data finale impossibile", "01-03-2024", "31-04-2024",
                "'Data fine occupazione' richiede una data valida gg-MM-aaaa");
            Carica("Rilancio del lotto con date gg-MM-aaaa", "20261203", "C", 4, 3);
        }

        private void VerificaVincoliUtenti()
        {
            // La sessione ETL non ha alcun diritto di scrittura diretta.
            SqlConnection sql = _db.Amministrazione;
            const string inserisce = @"INSERT INTO tari_utenti_sepi.UTENTI
                (ncf, superficie, data_inizio_occupazione, data_fine_occupazione) VALUES ";

            // Prove dirette, indipendenti dalla validazione CSV. Nessuna riga di prova resta nello snapshot.
            using (SqlTransaction prova = sql.BeginTransaction())
            {
                using SqlCommand validi = new(inserisce + @"
                    (NULL, NULL, '20240229', NULL),
                    (1, 0.01, '20240229', '20240229'),
                    (32767, 99999999.99, '20240229', '20240301')", sql, prova);
                validi.ExecuteNonQuery();
                prova.Rollback();
            }
            Superato("UTENTI accetta valori facoltativi nulli, estremi positivi e date coincidenti");

            RifiutaComando(sql, inserisce + "(0, NULL, '20240229', NULL)", 547);
            RifiutaComando(sql, inserisce + "(-1, NULL, '20240229', NULL)", 547);
            RifiutaComando(sql, inserisce + "(NULL, 0, '20240229', NULL)", 547);
            RifiutaComando(sql, inserisce + "(NULL, -0.01, '20240229', NULL)", 547);
            Superato("UTENTI rifiuta lo zero e i valori negativi per NCF e superficie");

            RifiutaComando(sql, inserisce + "(NULL, NULL, NULL, NULL)", 515);
            RifiutaComando(sql, inserisce + "(NULL, NULL, '20240229', '20240228')", 547);
            Superato("UTENTI rifiuta inizio assente e fine anteriore all'inizio");
        }
    }
}
