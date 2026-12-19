-- Disabilita l'invio al client dei messaggi sul numero di righe interessate da ciascuna istruzione.
SET NOCOUNT ON;

-- Imposta il rollback dell'intera transazione in caso di errore di esecuzione.
SET XACT_ABORT ON;

-- ============================================================================
-- 1. CONTROLLI PRELIMINARI E PREREQUISITI DI SISTEMA
-- ============================================================================

-- Verifica che la versione principale (Major Version) dell'istanza SQL Server sia almeno la 16 (SQL Server 2022).
-- TRY_CONVERT evita errori se SERVERPROPERTY restituisce un tipo inatteso; se inferiore a 16 o NULL, interrompe l'esecuzione con errore personalizzato 51000.
IF TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) < 16 OR TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) IS NULL
    THROW 51000, N'Richiesto SQL Server 2022 (16.x) o successivo, previa approvazione DBA.', 1;

-- Verifica che il database corrente abbia un livello di compatibilità almeno pari a 160 (SQL Server 2022).
-- Impedisce l'esecuzione su database migrati ma lasciati in modalità compatibilità precedente, senza alterare configurazioni in automatico.
IF NOT EXISTS (SELECT 1 FROM sys.databases WHERE database_id = DB_ID() AND compatibility_level >= 160)
    THROW 51000, N'Compatibility level almeno pari a 160 richiesto. Nessuna modifica automatica.', 1;


-- ============================================================================
-- 2. CREAZIONE DELLO SCHEMA IN TRANSAZIONE ATOMICA
-- ============================================================================

-- Avvia il blocco di gestione delle eccezioni per intercettare eventuali errori durante la creazione dello schema.
BEGIN TRY

    -- Avvia una transazione esplicita: se anche una sola istruzione fallisce, tutte le modifiche precedenti vengono annullate.
    BEGIN TRANSACTION;

    -- Verifica che non siano già presenti schemi preesistenti dell'architettura (nota: il controllo verifica gli schemi elencati nella clausola IN)
    -- In caso affermativo, blocca l'installazione iniziale con codice errore 51002
    IF EXISTS (SELECT 1 FROM sys.schemas WHERE name IN (N'tari_utenti_sepi'))
      THROW 51002, N'Schema [tari_utenti_sepi] già presente: installazione iniziale non consentita. Usare verifica o migrazione.', 1;

    -- Crea lo schema 'tari_utenti_sepi' assegnandone la proprietà (AUTHORIZATION) all'utenza di sistema 'dbo'.
    -- Eseguito tramite SQL dinamico (sp_executesql) perché CREATE SCHEMA deve essere la prima istruzione di un batch T-SQL.
    EXEC sys.sp_executesql N'CREATE SCHEMA [tari_utenti_sepi] AUTHORIZATION dbo;';

    -- Aggiunge una proprietà estesa (metadato documentale) allo schema appena creato per descriverne lo scopo nel catalogo di sistema
    EXEC sys.sp_addextendedproperty 
        @name = N'MS_Description',                                                  -- Nome standard riconosciuto dagli strumenti SQL (SSMS, generatori doc)
        @value = N'Schema contenente le tabelle degli utenti TARI gestiti da SEPi', -- Testo descrittivo dello schema
        @level0type = N'SCHEMA', @level0name = N'tari_utenti_sepi';                 -- Specifica che l'oggetto target è lo schema 'tari_utenti_sepi'

    -- Conferma definitivamente tutte le operazioni eseguite nella transazione
    COMMIT TRANSACTION;

    -- Restituisce un messaggio informativo nei log di esecuzione del client
    PRINT N'Schema creato con successo.';

-- Chiude il blocco TRY e apre il blocco di gestione degli errori
END TRY
BEGIN CATCH

    -- Verifica se esiste una transazione ancora aperta (XACT_STATE() = 1 attiva, -1 non committabile, 0 nessuna)
    -- In caso affermativo, annulla tutte le modifiche parziali per lasciare il database pulito
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;

    -- Rilancia l'eccezione originale al chiamante mantenendo numero errore, gravità, stato e riga esatta
    THROW;

-- Chiude il blocco di gestione degli errori
END CATCH;
