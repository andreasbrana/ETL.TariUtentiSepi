using System;
using System.Diagnostics;
using System.IO;
using static ETL.TariUtentiSepi.Tests.FlussoSintetico;

namespace ETL.TariUtentiSepi.Tests
{
    internal sealed partial class Program
    {
        private const string Tentativi = "tari_utenti_sepi.UTENTI_ESECUZIONI";

        private void ControllaTentativo(Guid id, string condizione)
        {
            string modo = _argomenti == "-a" ? "Manuale" : "Pianificata";
            if ((int)_db.Valore($@"SELECT COUNT(*) FROM {Tentativi}
                WHERE id_esecuzione = '{id}' AND modalita = '{modo}' AND durata_ms >= 0 AND ({condizione})") != 1)
                throw new InvalidDataException("P2.04 - Stato del tentativo inatteso. Atteso " + condizione);
        }

        private string Appoggio(Guid id) => Path.Combine(_cartella, "EsecuzioniDaRecuperare", $"{id:D}.json");

        private void VerificaP204()
        {
            const string iniziale = "20260821", lotto = "20260822";
            string csv = Csv("B", 3);
            if ((int)_db.Valore($@"SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('{Tentativi}')
                AND collation_name = 'Latin1_General_100_CI_AS_SC'") != 6)
                throw new InvalidDataException("P2.04 - Collation del registro non conforme.");
            Carica("P2.04 - Tentativo pubblicato", iniziale, "A", 3, 1);
            Guid primo = IdEsecuzione(LeggeLog());
            ControllaTentativo(primo, $"lotto = '{iniziale}' AND fase = 'Fine' AND codice = 0 AND caricate = 3 " +
                "AND evidenza = 'Confermata' AND recupero = 'NonRipetere' AND fine_utc >= avvio_utc");
            _db.Esegue(File.ReadAllText(Path.Combine("Database", "DDL", "CreazioneStoredProcedure.sql")));
            VerificaInvarianza("P2.04 - Duplicato con GUID distinto", iniziale, csv, "lotto già acquisito", 0);
            ControllaTentativo(IdEsecuzione(LeggeLog()), "codice = 0 AND caricate = 0 AND evidenza = 'GiaAcquisito'");
            ControllaTentativo(primo, "evidenza = 'Confermata'");
            Superato("P2.04 - Riapplicazione DDL conserva lo storico");

            VerificaInvarianza("P2.04 - Nessun lotto", lotto, null, "nessun aggiornamento disponibile");
            ControllaTentativo(IdEsecuzione(LeggeLog()), "codice = 1 AND lotto IS NULL AND fase = 'Ricerca'");
            VerificaInvarianza("P2.04 - Validazione interrotta", lotto, Csv("B", 1) + "errato;\n", "riga CSV 3");
            ControllaTentativo(IdEsecuzione(LeggeLog()), "codice = 1 AND lette = 2 AND validate = 1 AND scartate = 1 " +
                "AND caricate = 0 AND evidenza = 'NonPubblicata'");

            _db.Esegue($"DENY EXECUTE ON tari_utenti_sepi.RegistraEsecuzione TO [{_db.Utente}]");
            try
            {
                VerificaInvarianza("P2.04 - Apertura registro negata", lotto, csv, "errore SQL 229",
                    riepilogo: "categoria=Autorizzazione lette=0");
            }
            finally { _db.Esegue($"REVOKE EXECUTE ON tari_utenti_sepi.RegistraEsecuzione FROM [{_db.Utente}]"); }
            Guid negato = IdEsecuzione(LeggeLog());
            Recupera(negato, applica: true);
            ControllaTentativo(negato, "codice = 1 AND categoria = 'Autorizzazione' AND lotto IS NULL");
            Superato("P2.04 - Recupero amministrativo di un tentativo assente");

            _db.Esegue($@"CREATE TRIGGER tari_utenti_sepi.guasto ON {Tentativi} AFTER INSERT AS
                WAITFOR DELAY '00:00:20';");
            try
            {
                var tempo = Stopwatch.StartNew();
                VerificaInvarianza("P2.04 - Timeout in apertura del registro", lotto, csv, "esito locale",
                    riepilogo: "categoria=RegistroEsecuzioni lette=0");
                VerificaTimeout(tempo, "registro_esecuzioni", 5);
            }
            finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.guasto"); }

            // Il trigger impedisce la conferma dell'ultimo avanzamento prima della transazione.
            _db.Esegue($@"CREATE TRIGGER tari_utenti_sepi.guasto ON {Tentativi} AFTER UPDATE AS
                IF EXISTS (SELECT 1 FROM inserted WHERE fase = 'Caricamento') THROW 51100, 'guasto', 1;");
            try
            {
                VerificaInvarianza("P2.04 - Arresto obbligatorio prima della pubblicazione", lotto, csv,
                    "esito locale", riepilogo: "categoria=RegistroEsecuzioni lette=3 validate=3");
            }
            finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.guasto"); }
            Guid bloccato = IdEsecuzione(LeggeLog());
            ControllaTentativo(bloccato, "codice IS NULL AND fase = 'Registro' AND fine_utc IS NULL");
            Recupera(bloccato, applica: true);
            ControllaTentativo(bloccato, "codice = 1 AND evidenza = 'NonPubblicata' AND caricate = 0");
            Superato("P2.04 - Recupero dopo guasto prima del commit");

            _db.Esegue($@"CREATE TRIGGER tari_utenti_sepi.guasto ON {RegistroSql} AFTER INSERT AS
                THROW 51101, 'guasto', 1;");
            try { VerificaInvarianza("P2.04 - Tentativo conservato al rollback", lotto, csv, "aggiornamento registro fallito"); }
            finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.guasto"); }
            ControllaTentativo(IdEsecuzione(LeggeLog()), "codice = 1 AND fase = 'Registro' AND caricate = 0 AND validate = 3");

            VerificaInterruzione(lotto, csv);
            _db.Esegue($@"CREATE TRIGGER tari_utenti_sepi.guasto ON {Tentativi} AFTER UPDATE AS
                IF EXISTS (SELECT 1 FROM inserted WHERE codice = 0) THROW 51102, 'guasto', 1;");
            string log;
            try { log = Avvia("P2.04 - Guasto dopo il commit", lotto, csv, 1, "commit già confermato"); }
            finally { _db.Esegue("DROP TRIGGER tari_utenti_sepi.guasto"); }
            Guid id = IdEsecuzione(log);
            ControllaTentativo(id, "codice IS NULL AND fase = 'Caricamento' AND fine_utc IS NULL");
            if (!log.Contains("recupero=NonRipetere") || log.Contains("FINE AGGIORNAMENTO") ||
                (Guid)_db.Valore($"SELECT id_esecuzione FROM {RegistroSql} WHERE aggiornamento = '{lotto}'") != id)
                throw new InvalidDataException("P2.04 - Commit confermato non identificato.");
            _db.VerificaCaricamento(lotto, "B", 3, 2);
            string locale = File.ReadAllText(Appoggio(id));
            VerificaRiservatezza(locale);
            Superato("P2.04 - Commit confermato e guasto della registrazione finale", 1);

            RifiutaComando(_db.Amministrazione, $@"EXEC tari_utenti_sepi.RegistraEsecuzione
                N'{locale}', 1, '{Guid.NewGuid()}'", 51043);
            Recupera(id, applica: false);
            Recupera(id, applica: true, istanzaErrata: true);
            Recupera(id, applica: true, guidErrato: true);
            ControllaTentativo(id, "codice IS NULL");
            Recupera(id, applica: true);
            Recupera(id, applica: true);
            ControllaTentativo(id, "codice = 1 AND categoria = 'RegistroEsecuzioni' AND evidenza = 'Confermata' " +
                "AND caricate = 3 AND recupero = 'NonRipetere' AND fine_utc IS NOT NULL");
            if (File.ReadAllText(Appoggio(id)) != locale)
                throw new InvalidDataException("P2.04 - File di appoggio alterato.");
            RifiutaComando(_db.Amministrazione, $@"EXEC tari_utenti_sepi.RegistraEsecuzione
                N'{locale.Replace("RegistroEsecuzioni", "Log")}', 1, '{id}'", 51044);
            Superato("P2.04 - Anteprima, destinazione, GUID, idempotenza e conflitto");
            VerificaInvarianza("P2.04 - Nessuna ripubblicazione dopo il recupero", lotto, csv, "lotto già acquisito", 0);
        }

        private void VerificaInterruzione(string lotto, string csv)
        {
            File.Delete(Log);
            PreparaCsv(lotto, csv);
            BloccaPubblicazione();
            Guid id;
            try
            {
                using var processo = Process.Start(new ProcessStartInfo(Eseguibile, _argomenti)
                {
                    UseShellExecute = false, WorkingDirectory = _cartella, RedirectStandardOutput = true
                });
                try
                {
                    processo.StandardOutput.ReadToEndAsync();
                    AttendeProcessi(1);
                    id = IdEsecuzione(LeggeLog());
                }
                finally
                {
                    if (!processo.HasExited) processo.Kill();
                    if (!processo.WaitForExit(5000)) throw new InvalidDataException("Processo di prova ancora attivo.");
                }
            }
            finally { SbloccaPubblicazione(); }
            ControllaTentativo(id, "codice IS NULL AND evidenza IS NULL AND fine_utc IS NULL " +
                "AND fase = 'Caricamento' AND validate = 3 AND caricate IS NULL");
            Superato("P2.04 - Processo interrotto senza dichiarare rollback o successo");
        }

        private void Recupera(Guid id, bool applica, bool istanzaErrata = false, bool guidErrato = false)
        {
            string istanza = istanzaErrata ? "ERRATA" : Environment.MachineName + @"\SEPITEST";
            string file = Appoggio(id);
            if (!File.Exists(file)) throw new InvalidDataException("P2.04 - Scheda locale assente.");
            string argomenti = $@"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File Strumenti\Recupera-Esecuzione.ps1
                -File ""{file}"" -IdEsecuzione {(guidErrato ? Guid.NewGuid() : id)}
                -Server ""{DatabaseDiProva.Server}"" -IstanzaAttesa ""{istanza}"" -Database {_db.Nome}".Replace("\n", " ").Replace("\r", " ");
            using var processo = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                argomenti + (applica ? " -Applica" : ""))
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            });
            var output = processo.StandardOutput.ReadToEndAsync();
            var errori = processo.StandardError.ReadToEndAsync();
            if (!processo.WaitForExit(20000))
            {
                processo.Kill();
                throw new InvalidDataException("P2.04 - Timeout del recupero amministrativo.");
            }
            bool rifiuto = istanzaErrata || guidErrato;
            if ((processo.ExitCode != 0) != rifiuto || (!rifiuto && !output.Result.Contains(id.ToString())) ||
                !errori.IsCompleted && !errori.Wait(2000))
                throw new InvalidDataException("P2.04 - Esito imprevisto dello strumento amministrativo.");
        }
    }
}
