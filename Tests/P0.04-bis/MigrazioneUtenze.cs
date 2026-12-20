using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using ETL.TariUtentiSepi.Classi;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private void VerificaP009Bis()
        {
            string sql = File.ReadAllText(Path.Combine("Database", "Migrazioni", "P0.09-bis.sql"));
            string applica = sql.Replace("DECLARE @applica bit = 0;", "DECLARE @applica bit = 1;");
            if (sql == applica)
                throw new InvalidDataException("La modalità predefinita deve essere la sola diagnosi.");

            void Rifiuta(string script, int numero)
            {
                string utenti = _db.Utenti(), registro = _db.Registro(), schema = SchemaUtenze();
                try { _db.Esegue(script); }
                catch (SqlException errore) when (errore.Errors.Cast<SqlError>().Any(e => e.Number == numero))
                {
                    if ((int)_db.Valore("SELECT CONVERT(int, @@TRANCOUNT)") != 0 ||
                        utenti != _db.Utenti() || registro != _db.Registro() || schema != SchemaUtenze())
                        throw new InvalidDataException("Migrazione rifiutata con effetti persistenti.");
                    return;
                }
                throw new InvalidDataException($"Atteso errore SQL {numero} durante P0.09-bis.");
            }

            Rifiuta(sql, 51007);
            PreparaSchemaAlpha4();
            _db.Esegue("ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN ncf nvarchar(5) NULL;");
            Rifiuta(applica, 51007);
            _db.Esegue("ALTER TABLE tari_utenti_sepi.UTENTI ALTER COLUMN ncf nvarchar(4) NULL;");
            Superato("P0.09-bis riconosce schema tipizzato e struttura inattesa");

            _db.Esegue(@"CREATE USER lettore_diagnosi WITHOUT LOGIN;
                GRANT SELECT ON tari_utenti_sepi.UTENTI TO lettore_diagnosi;
                GRANT SELECT ON tari_utenti_sepi.UTENTI_AGGIORNAMENTI TO lettore_diagnosi;");

            DataRow VerificaRiepilogo(long righe, long incompatibili, string stato, int? cardinalita)
            {
                string utenti = _db.Utenti(), registro = _db.Registro();
                _db.Esegue("EXECUTE AS USER = 'lettore_diagnosi';");
                DataRow r;
                try { r = _db.Riepilogo(sql); }
                finally { _db.Esegue("REVERT;"); }

                if (_db.Utenti() != utenti || _db.Registro() != registro || (int)_db.Valore("SELECT CONVERT(int, @@TRANCOUNT)") != 0)
                    throw new InvalidDataException("La diagnosi ha modificato i dati o lasciato aperta una transazione.");
                if ((bool)r["applicata"] || r.Table.Columns.Count != 17 || (long)r["righe"] != righe ||
                    (long)r["righe_incompatibili"] != incompatibili || (string)r["riscontro_registro"] != stato ||
                    !Equals(r["righe_ultimo_caricamento"], (object)cardinalita ?? DBNull.Value))
                    throw new InvalidDataException("Conteggi o riscontro del registro errati.");
                return r;
            }

            VerificaRiepilogo(0, 0, "registro_vuoto", null);
            Rifiuta(applica, 51006);
            Superato("P0.09-bis rimanda al percorso originale con UTENTI vuota");

            _db.Esegue(@"INSERT INTO tari_utenti_sepi.UTENTI
                    (ncf, superficie, data_inizio_occupazione, data_fine_occupazione) VALUES
                (N'0003', N'99.999.999,99', N'29/02/2024', N'29/02/2024'),
                (N'0,00', N'0,0', N'01/12/2024', NULL),
                (NULL, N'  ', N'31/12/2024', NCHAR(9)),
                (N' 1 ', N'1.234,5', N'01/01/2025', N'02/01/2025'),
                (N'0000', N'12', N'01/01/2025', N'');
                INSERT INTO tari_utenti_sepi.UTENTI_AGGIORNAMENTI (aggiornamento, cardinalita, data_ora)
                VALUES ('20261201', NULL, '20261201');");
            DataRow validi = VerificaRiepilogo(5, 0, "cardinalita_assente", null);
            if ((long)validi["ncf_zero"] != 2 || (long)validi["ncf_assente"] != 1 ||
                (long)validi["superficie_zero"] != 1 || (long)validi["superficie_assente"] != 1 ||
                (long)validi["fine_assente"] != 3)
                throw new InvalidDataException("Numeri zero o campi facoltativi assenti conteggiati in modo errato.");
            Rifiuta(applica, 51008);
            Superato("P0.09-bis distingue assenze e zeri con i soli permessi SELECT e blocca la cardinalità assente");

            _db.Esegue(@"INSERT INTO tari_utenti_sepi.UTENTI
                    (ncf, superficie, data_inizio_occupazione, data_fine_occupazione) VALUES
                (N'2', N',50', N'01/01/2025', NULL),
                (N'2', N',5', N'01/01/2025', NULL),
                (N'1,00', N'12.34,56', NULL, N'31/02/2024'),
                (N'-1', N'0,005', N'29/02/2023', NULL),
                (N'2', N'100000000', N'03/01/2024', N'02/01/2024'),
                (N'+1', N'1..123', N'1/01/2024', NULL),
                (N'3', N'1,', N'01/01/2024 ', NULL),
                (N'4', N'-1', N'', N'31/12/2024');
                INSERT INTO tari_utenti_sepi.UTENTI_AGGIORNAMENTI (aggiornamento, cardinalita, data_ora)
                VALUES ('20261202', 5, '20261202');");
            DataRow casi = VerificaRiepilogo(13, 6, "discordante", 5);
            if ((long)casi["superficie_senza_intero"] != 2 || (long)casi["superficie_anomala"] != 6 ||
                (long)casi["ncf_anomalo"] != 3 || (long)casi["inizio_assente"] != 2 ||
                (long)casi["inizio_anomalo"] != 3 || (long)casi["fine_anomala"] != 1 ||
                (long)casi["date_invertite"] != 1)
                throw new InvalidDataException("Conteggio delle anomalie dello storico errato.");
            Rifiuta(applica, 51008);
            Superato("P0.09-bis conta una sola volta le righe con più anomalie e distingue le superfici senza intero");

            _db.Esegue(@"INSERT INTO tari_utenti_sepi.UTENTI_AGGIORNAMENTI (aggiornamento, cardinalita, data_ora)
                         VALUES ('20261203', 13, '20261202');");
            VerificaRiepilogo(13, 6, "coincidente", 13);
            Rifiuta(applica, 51009);
            Superato("P0.09-bis a parità di orario usa il lotto maggiore senza nascondere le anomalie");

            // Solo nel database effimero, prepara sei righe compatibili e un'identità non contigua.
            _db.Esegue(@"UPDATE tari_utenti_sepi.UTENTI SET ncf = N'7', superficie = N'0,01',
                    data_inizio_occupazione = N'13/02/2024', data_fine_occupazione = NULL WHERE id >= 8;
                SET IDENTITY_INSERT tari_utenti_sepi.UTENTI ON;
                INSERT INTO tari_utenti_sepi.UTENTI (id, codice_soggetto, foglio, numero, subalterno,
                    fonte_aggiornamento_ncf, ncf, superficie, data_inizio_occupazione)
                VALUES (42, N'00000321', N'007', N'05/2', N'0A  B', N'00DA  ANAGRAFE', N'', N',0', N'01/12/2024');
                SET IDENTITY_INSERT tari_utenti_sepi.UTENTI OFF;
                UPDATE tari_utenti_sepi.UTENTI_AGGIORNAMENTI SET cardinalita = 14 WHERE aggiornamento = '20261203';");
            VerificaRiepilogo(14, 0, "coincidente", 14);

            // Il controllo deve essere ripetuto a ogni tentativo, anche dopo una diagnosi favorevole.
            _db.Esegue("UPDATE tari_utenti_sepi.UTENTI SET superficie = N',501' WHERE id = 42;");
            Rifiuta(applica, 51009);
            _db.Esegue("UPDATE tari_utenti_sepi.UTENTI SET superficie = N',0' WHERE id = 42;");
            Superato("P0.09-bis una sola anomalia sopraggiunta blocca tutte le righe senza arrotondare");

            var configurazione = new Configurazione(Ini);
            if (!configurazione.Legge(out _))
                throw new InvalidDataException("Configurazione SQL di prova non valida.");
            using (var altra = configurazione.Accesso.ApreConnessione())
            using (var transazione = altra.BeginTransaction())
            using (var comando = new SqlCommand("tari_utenti_sepi.AcquisisciBlocco", altra, transazione)
                { CommandType = System.Data.CommandType.StoredProcedure })
            {
                if ((int)comando.ExecuteScalar() != 0)
                    throw new InvalidDataException("Blocco ETL di prova non acquisito.");
                Rifiuta(applica, 51004);
                transazione.Rollback();
            }
            Superato("P0.09-bis rispetta il blocco di caricamento di un'altra sessione ETL");

            _db.Esegue(@"CREATE TRIGGER tari_utenti_sepi.tr_prova ON tari_utenti_sepi.UTENTI AFTER UPDATE AS
                         THROW 51110, 'Trigger inatteso.', 1;");
            Rifiuta(applica, 51007);
            _db.Esegue("DROP TRIGGER tari_utenti_sepi.tr_prova;");
            Superato("P0.09-bis non esegue né disabilita trigger DML personalizzati");

            // Inietta l'errore solo dopo l'UPDATE e due ALTER COLUMN già riuscite.
            _db.Esegue(@"CREATE TRIGGER interrompi_ddl ON DATABASE FOR ALTER_TABLE AS
                IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
                           AND name = N'superficie' AND user_type_id = TYPE_ID(N'decimal'))
                    THROW 51111, 'Errore DDL di prova.', 1;");
            Rifiuta(applica, 51111);
            _db.Esegue("DROP TRIGGER interrompi_ddl ON DATABASE;");
            Superato("P0.09-bis rollback di dati e schema dopo un errore DDL a conversione iniziata");

            string registroPrima = _db.Registro();
            string datiPrima = ColonneInvariate();
            DataRow esito = _db.Riepilogo("SET DATEFORMAT mdy; " + applica);
            if (!(bool)esito["applicata"] || (long)esito["righe"] != 14 ||
                (long)esito["superficie_senza_intero"] != 3 || (long)esito["righe_incompatibili"] != 0 ||
                registroPrima != _db.Registro() || datiPrima != ColonneInvariate() ||
                (int)_db.Valore("SELECT CONVERT(int, @@TRANCOUNT)") != 0)
                throw new InvalidDataException("Riscontro finale errato o dati estranei alla migrazione modificati.");
            VerificaValoriMigrati();
            Superato("P0.09-bis converte le quattro colonne, conserva ID, altre colonne e registro");
            Rifiuta(applica, 51007);
            Superato("P0.09-bis impedisce una seconda conversione dello snapshot tipizzato");
            VerificaInvarianza("Lotto già registrato dopo P0.09-bis", "20261203", Csv("C", 4), "lotto già acquisito", 0);
            Carica("Nuovo lotto dopo P0.09-bis", "20261204", "D", 11, 4);
        }

        private string SchemaUtenze() => (string)_db.Valore(@"SELECT (
            SELECT name, user_type_id, max_length, [precision], scale, is_nullable
            FROM sys.columns WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
            ORDER BY column_id FOR JSON PATH)");

        private string ColonneInvariate() => (string)_db.Valore(@"SELECT (
            SELECT id, codice_soggetto, cognome_denominazione, nome, codice_fiscale, partita_iva,
                   indirizzo_residenza, comune_residenza, cap_residenza, provincia_residenza, ui,
                   specie, denominazione_via, civico, bis, cap_ui, domestica_non_domestica,
                   codice_tessera, tessera_piattaforma, codice_via, categoria, sub_categoria,
                   descrizione_categoria, foglio, numero, subalterno, fonte_aggiornamento_ncf
            FROM tari_utenti_sepi.UTENTI ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES)");

        private void VerificaValoriMigrati()
        {
            if ((int)_db.Valore(@"SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI WHERE
                (id = 1 AND ncf = 3 AND superficie = 99999999.99
                    AND data_inizio_occupazione = '20240229' AND data_fine_occupazione = '20240229')
                OR (id IN (2, 42) AND ncf IS NULL AND superficie IS NULL
                    AND data_inizio_occupazione = '20241201' AND data_fine_occupazione IS NULL)
                OR (id = 3 AND ncf IS NULL AND superficie IS NULL
                    AND data_inizio_occupazione = '20241231' AND data_fine_occupazione IS NULL)
                OR (id = 4 AND ncf = 1 AND superficie = 1234.50
                    AND data_inizio_occupazione = '20250101' AND data_fine_occupazione = '20250102')
                OR (id = 5 AND ncf IS NULL AND superficie = 12
                    AND data_inizio_occupazione = '20250101' AND data_fine_occupazione IS NULL)
                OR (id IN (6, 7) AND ncf = 2 AND superficie = 0.50
                    AND data_inizio_occupazione = '20250101' AND data_fine_occupazione IS NULL)
                OR (id BETWEEN 8 AND 13 AND ncf = 7 AND superficie = 0.01
                    AND data_inizio_occupazione = '20240213' AND data_fine_occupazione IS NULL)") != 14)
                throw new InvalidDataException("Valori tipizzati diversi da quelli attesi.");
        }
    }
}
