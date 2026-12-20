using System;
using System.IO;
using System.Text;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void VerificaP202()
        {
            // Le modifiche avvengono esclusivamente nel database effimero di questa prova.
            string ddl = File.ReadAllText(Path.Combine("Database", "DDL", "CreazioneStoredProcedure.sql"));
            _db.Esegue("CREATE PROCEDURE tari_utenti_sepi.Estranea AS SELECT 1");
            RifiutaComando(_db.Amministrazione, ddl, 51012);
            _db.Esegue("DROP PROCEDURE tari_utenti_sepi.Estranea");
            Superato("P2.02 - Installazione respinta con moduli estranei");

            _db.Esegue(@"REVOKE EXECUTE ON SCHEMA::tari_utenti_sepi FROM etl_tari_caricamento;
                GRANT SELECT, UPDATE ON tari_utenti_sepi.UTENTI TO etl_tari_caricamento;");
            RifiutaComando(_db.Amministrazione, ddl, 51013);
            if ((int)_db.Valore(@"SELECT COUNT(*) FROM sys.database_permissions
                    WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID('etl_tari_caricamento')
                    AND class = 1 AND major_id = OBJECT_ID('tari_utenti_sepi.UTENTI')
                    AND permission_name IN ('SELECT', 'UPDATE') AND state = 'G'") != 2)
                throw new InvalidDataException("Ripristino dei permessi incompleto dopo il rifiuto.");
            _db.Esegue("REVOKE UPDATE ON tari_utenti_sepi.UTENTI FROM etl_tari_caricamento");
            _db.Esegue(ddl);
            Superato("P2.02 - Privilegio inatteso, rollback integrale e nuova installazione");

            // Oracolo indipendente dalla mappa del serializzatore. Una stringa vuota
            // e un NULL, caratteri da proteggere nel JSON e un carattere supplementare.
            const string lotto = "20260804";
            const string nome = "\t\"Città d’Oro\" \\ \U0001F331  ";
            string csv = Intestazione + $"00000001;{nome};Anna;CF04;00005;VIA 6;Comune 7;00008;XX;UI010;" +
                "VIA;Via 12;013;;00015;ND;29-02-2024;;T019;TP020;V021;C022;S023;Test 24;" +
                "00025,00;0026/2;00A 027;0003; 00DA  TEST,00 ;1.234,56;\n";
            File.WriteAllText(Ini, File.ReadAllText(Ini).Replace("windows-1252", "utf-8"));
            string file = Path.Combine(_cartella, $"test_{lotto}_sepi.csv");
            byte[] bytes = Encoding.UTF8.GetBytes(csv);
            File.WriteAllBytes(file, bytes);
            File.WriteAllText(file + ".manifest", Manifest(lotto, bytes, 1));
            string log = VerificaProcesso(0, "aggiornamento importato - " + lotto);
            VerificaPubblicazione(log, lotto, 1);

            var riga = _db.Riepilogo(@"SELECT codice_soggetto, cognome_denominazione, nome,
                codice_fiscale, partita_iva, indirizzo_residenza, comune_residenza, cap_residenza,
                provincia_residenza, ui, specie, denominazione_via, civico, bis, cap_ui,
                domestica_non_domestica, data_inizio_occupazione, data_fine_occupazione,
                codice_tessera, tessera_piattaforma, codice_via, categoria, sub_categoria,
                descrizione_categoria, foglio, numero, subalterno, ncf, fonte_aggiornamento_ncf, superficie
                FROM tari_utenti_sepi.UTENTI");
            object[] attesi = {
                "00000001", nome, "Anna", "CF04", "00005", "VIA 6", "Comune 7", "00008", "XX", "UI010",
                "VIA", "Via 12", "013", "", "00015", "ND", new DateTime(2024, 2, 29), DBNull.Value,
                "T019", "TP020", "V021", "C022", "S023", "Test 24", "25", "26/2", "A 027", (short)3,
                "DA  TEST", 1234.56m
            };
            for (int i = 0; i < attesi.Length; i++)
                if (!attesi[i].Equals(riga[i]))
                    throw new InvalidDataException("Valore SQL inatteso in " + riga.Table.Columns[i].ColumnName);
            Superato("P2.02 - Corrispondenza dei 30 valori dal CSV UTF-8 alle colonne SQL", 0);
        }
    }
}
