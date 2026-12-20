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

-- Controlla l'esistenza delle tabelle 'tari_utenti_sepi.UTENTI' e 'tari_utenti_sepi.UTENTI_AGGIORNAMENTI' nel database corrente interrogando i metadati di sistema.
-- Se OBJECT_ID restituisce NULL per almeno una delle due tabelle (filtrate per tipo 'U' = User Table), lo script viene bloccato prima di aprire qualsiasi transazione.
IF OBJECT_ID(N'tari_utenti_sepi.UTENTI', N'U') IS NULL
   OR OBJECT_ID(N'tari_utenti_sepi.UTENTI_AGGIORNAMENTI', N'U') IS NULL
    THROW 51000, N'Una o entrambe le tabelle [tari_utenti_sepi].[UTENTI] e [tari_utenti_sepi].[UTENTI_AGGIORNAMENTI] non esistono nel database corrente.', 1;


-- ============================================================================
-- 2. CREAZIONE DELLE STRUTTURE DATI IN TRANSAZIONE ATOMICA
-- ============================================================================

-- Avvia il blocco di gestione delle eccezioni per intercettare eventuali errori durante la creazione degli oggetti.
BEGIN TRY

    -- Avvia una transazione esplicita: se anche una sola istruzione DDL fallisce, tutte le modifiche precedenti vengono annullate.
    BEGIN TRANSACTION;

    -- P2.02. Testi fissi, senza SQL costruito con valori del chiamante.
    -- Il proprietario risolve i metadati invisibili al ruolo e può eseguire il reseed.
    -- Le normali letture e scritture usano la catena di proprietà dello schema.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.VerificaInstallazione
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            SELECT CASE WHEN OBJECT_ID(N''tari_utenti_sepi.UTENTI'', N''U'') IS NOT NULL
                             AND OBJECT_ID(N''tari_utenti_sepi.UTENTI_AGGIORNAMENTI'', N''U'') IS NOT NULL
                        THEN 1 ELSE 0 END;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.GiaAcquisito @lotto char(8)
        AS
        BEGIN
            SET NOCOUNT ON;
            SELECT COUNT(*) FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
            WHERE aggiornamento = @lotto;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.AcquisisciBlocco
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            IF XACT_STATE() <> 1
                THROW 51003, N''Transazione di caricamento mancante.'', 1;

            DECLARE @id int = OBJECT_ID(N''tari_utenti_sepi.UTENTI'', N''U'');
            IF @id IS NULL THROW 51000, N''UTENTI non disponibile.'', 1;
            DECLARE @risorsa nvarchar(255) = CONCAT(N''ETL.TariUtentiSepi:UTENTI:'', @id);
            DECLARE @esito int;
            EXEC @esito = sys.sp_getapplock @Resource = @risorsa, @DbPrincipal = ''public'',
                @LockMode = ''Exclusive'', @LockOwner = ''Transaction'', @LockTimeout = 10000;
            SELECT @esito;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.RichiediBlocco
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            IF XACT_STATE() <> 1
                THROW 51003, N''Transazione di caricamento mancante.'', 1;

            DECLARE @id int = OBJECT_ID(N''tari_utenti_sepi.UTENTI'', N''U'');
            IF @id IS NULL THROW 51000, N''UTENTI non disponibile.'', 1;
            DECLARE @risorsa nvarchar(255) = CONCAT(N''ETL.TariUtentiSepi:UTENTI:'', @id);
            IF ISNULL(APPLOCK_MODE(N''public'', @risorsa, N''Transaction''), N'''') <> N''Exclusive''
                THROW 51004, N''Blocco esclusivo di caricamento mancante.'', 1;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.CercaLotto @lotto char(8)
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT TOP (1) aggiornamento FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI WITH (UPDLOCK, HOLDLOCK)
            WHERE aggiornamento >= @lotto ORDER BY aggiornamento;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.VerificaSchema
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT
                (SELECT COUNT(*) FROM sys.columns
                 WHERE object_id = OBJECT_ID(N''tari_utenti_sepi.UTENTI_AGGIORNAMENTI'', N''U'')
                 AND name = N''id_esecuzione'' AND user_type_id = TYPE_ID(N''uniqueidentifier'')
                 AND is_nullable = 1 AND is_computed = 0),
                (SELECT COUNT(*) FROM sys.columns
                 WHERE object_id = OBJECT_ID(N''tari_utenti_sepi.UTENTI'', N''U'') AND is_computed = 0 AND (
                    (name = N''ncf'' AND user_type_id = TYPE_ID(N''smallint'') AND is_nullable = 1)
                    OR (name = N''superficie'' AND user_type_id = TYPE_ID(N''decimal'')
                        AND [precision] = 10 AND [scale] = 2 AND is_nullable = 1)
                    OR (name = N''data_inizio_occupazione'' AND user_type_id = TYPE_ID(N''date'') AND is_nullable = 0)
                    OR (name = N''data_fine_occupazione'' AND user_type_id = TYPE_ID(N''date'') AND is_nullable = 1)
                ));
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.UltimaCardinalita
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT TOP (1) cardinalita FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
            ORDER BY data_ora DESC, aggiornamento DESC;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.ContaUtenti
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT COUNT_BIG(*) FROM tari_utenti_sepi.UTENTI;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.PreparaCaricamento
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            DELETE FROM tari_utenti_sepi.UTENTI WITH (TABLOCKX);
            DBCC CHECKIDENT (N''tari_utenti_sepi.UTENTI'', RESEED, 0) WITH NO_INFOMSGS;
        END;';

    -- Un array per batch, sempre come parametro Unicode. Nessun tipo tabellare
    -- da autorizzare con REFERENCES. Il testo passa per nvarchar(max) per non
    -- troncare in OPENJSON prima che intervengano le colonne di destinazione.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.InserisciUtenze @righe nvarchar(max)
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            IF ISNULL(ISJSON(@righe, ARRAY), 0) <> 1
                THROW 51011, N''Batch non valido.'', 1;

            INSERT INTO tari_utenti_sepi.UTENTI (
                codice_soggetto, cognome_denominazione, nome, codice_fiscale,
                partita_iva, indirizzo_residenza, comune_residenza, cap_residenza,
                provincia_residenza, ui, specie, denominazione_via,
                civico, bis, cap_ui, domestica_non_domestica,
                data_inizio_occupazione, data_fine_occupazione, codice_tessera, tessera_piattaforma,
                codice_via, categoria, sub_categoria, descrizione_categoria,
                foglio, numero, subalterno, ncf,
                fonte_aggiornamento_ncf, superficie
            )
            SELECT
                codice_soggetto, cognome_denominazione, nome, codice_fiscale,
                partita_iva, indirizzo_residenza, comune_residenza, cap_residenza,
                provincia_residenza, ui, specie, denominazione_via,
                civico, bis, cap_ui, domestica_non_domestica,
                data_inizio_occupazione, data_fine_occupazione, codice_tessera, tessera_piattaforma,
                codice_via, categoria, sub_categoria, descrizione_categoria,
                foglio, numero, subalterno, ncf,
                fonte_aggiornamento_ncf, superficie
            FROM OPENJSON(@righe) WITH (
                codice_soggetto nvarchar(max) ''strict $.codice_soggetto'',
                cognome_denominazione nvarchar(max) ''strict $.cognome_denominazione'',
                nome nvarchar(max) ''strict $.nome'',
                codice_fiscale nvarchar(max) ''strict $.codice_fiscale'',
                partita_iva nvarchar(max) ''strict $.partita_iva'',
                indirizzo_residenza nvarchar(max) ''strict $.indirizzo_residenza'',
                comune_residenza nvarchar(max) ''strict $.comune_residenza'',
                cap_residenza nvarchar(max) ''strict $.cap_residenza'',
                provincia_residenza nvarchar(max) ''strict $.provincia_residenza'',
                ui nvarchar(max) ''strict $.ui'',
                specie nvarchar(max) ''strict $.specie'',
                denominazione_via nvarchar(max) ''strict $.denominazione_via'',
                civico nvarchar(max) ''strict $.civico'',
                bis nvarchar(max) ''strict $.bis'',
                cap_ui nvarchar(max) ''strict $.cap_ui'',
                domestica_non_domestica nvarchar(max) ''strict $.domestica_non_domestica'',
                data_inizio_occupazione date ''strict $.data_inizio_occupazione'',
                data_fine_occupazione date ''strict $.data_fine_occupazione'',
                codice_tessera nvarchar(max) ''strict $.codice_tessera'',
                tessera_piattaforma nvarchar(max) ''strict $.tessera_piattaforma'',
                codice_via nvarchar(max) ''strict $.codice_via'',
                categoria nvarchar(max) ''strict $.categoria'',
                sub_categoria nvarchar(max) ''strict $.sub_categoria'',
                descrizione_categoria nvarchar(max) ''strict $.descrizione_categoria'',
                foglio nvarchar(max) ''strict $.foglio'',
                numero nvarchar(max) ''strict $.numero'',
                subalterno nvarchar(max) ''strict $.subalterno'',
                ncf smallint ''strict $.ncf'',
                fonte_aggiornamento_ncf nvarchar(max) ''strict $.fonte_aggiornamento_ncf'',
                superficie decimal(10,2) ''strict $.superficie''
            );
            IF @@ROWCOUNT NOT BETWEEN 1 AND 10000
                THROW 51011, N''Numero di righe del batch non valido.'', 1;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.RegistraLotto @lotto char(8), @cardinalita int, @esecuzione uniqueidentifier
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            INSERT INTO tari_utenti_sepi.UTENTI_AGGIORNAMENTI (aggiornamento, cardinalita, id_esecuzione)
            VALUES (@lotto, @cardinalita, @esecuzione);
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.LeggiRegistrazione @lotto char(8)
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT cardinalita, id_esecuzione FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
            WHERE aggiornamento = @lotto;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.VerificaCommit @lotto char(8)
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            SELECT u.presenti, ultimo.aggiornamento, ultimo.cardinalita,
                   lotto.aggiornamento, lotto.id_esecuzione, lotto.cardinalita
            FROM (SELECT COUNT_BIG(*) AS presenti FROM tari_utenti_sepi.UTENTI) u
            OUTER APPLY (SELECT TOP (1) aggiornamento, cardinalita
                         FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI ORDER BY aggiornamento DESC) ultimo
            LEFT JOIN tari_utenti_sepi.UTENTI_AGGIORNAMENTI lotto ON lotto.aggiornamento = @lotto;
        END;';

    -- Il DBA assegna separatamente gli utenti. Nessun login o segreto nello script.
    IF DATABASE_PRINCIPAL_ID(N'etl_tari_caricamento') IS NULL
        CREATE ROLE etl_tari_caricamento AUTHORIZATION dbo;
    IF NOT EXISTS (SELECT 1 FROM sys.database_principals
        WHERE name = N'etl_tari_caricamento' AND type = 'R' AND is_fixed_role = 0)
        THROW 51005, N'Nome del ruolo ETL già in uso.', 1;

    -- Lo schema è dedicato. Non estendere implicitamente EXECUTE a moduli estranei.
    IF EXISTS (SELECT 1 FROM sys.objects
               WHERE schema_id = SCHEMA_ID(N'tari_utenti_sepi')
                 AND type IN ('P', 'PC', 'X', 'FN', 'FS', 'AF', 'SN')
                 AND name NOT IN (
                    N'VerificaInstallazione', N'GiaAcquisito', N'AcquisisciBlocco', N'RichiediBlocco',
                    N'CercaLotto', N'VerificaSchema', N'UltimaCardinalita', N'ContaUtenti',
                    N'PreparaCaricamento', N'InserisciUtenze', N'RegistraLotto', N'LeggiRegistrazione',
                    N'VerificaCommit'
                 ))
        THROW 51012, N'Moduli estranei nello schema ETL. Verificare con il DBA.', 1;

    -- Aggiornamento da alpha.7 e installazione nuova seguono lo stesso percorso.
    REVOKE SELECT, INSERT ON OBJECT::tari_utenti_sepi.UTENTI FROM etl_tari_caricamento;
    REVOKE SELECT, INSERT ON OBJECT::tari_utenti_sepi.UTENTI_AGGIORNAMENTI FROM etl_tari_caricamento;
    REVOKE EXECUTE ON OBJECT::tari_utenti_sepi.PreparaCaricamento FROM etl_tari_caricamento;
    GRANT EXECUTE ON SCHEMA::tari_utenti_sepi TO etl_tari_caricamento;

    -- Rifiutare concessioni ulteriori al ruolo, senza modificare utenti o altri ruoli.
    IF EXISTS (SELECT 1 FROM sys.database_permissions p
               WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(N'etl_tari_caricamento')
                 AND p.state IN ('G', 'W')
                 AND ((p.class = 3 AND p.major_id = SCHEMA_ID(N'tari_utenti_sepi')
                       AND (p.permission_name <> N'EXECUTE' OR p.state = 'W'))
                   OR (p.class = 1 AND OBJECT_SCHEMA_NAME(p.major_id) = N'tari_utenti_sepi')))
        THROW 51013, N'Privilegi aggiuntivi sullo schema ETL. Verificare con il DBA.', 1;

    -- Conferma definitivamente tutte le operazioni eseguite nella transazione
    COMMIT TRANSACTION;

    -- Restituisce un messaggio informativo nei log di esecuzione del client
    PRINT N'Procedura e ruolo di caricamento predisposti.';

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
