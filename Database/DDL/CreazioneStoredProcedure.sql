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

    -- P2.04. Installare il registro insieme al contratto delle procedure, anche
    -- su impianti popolati. La riapplicazione non cancella la storia dei tentativi.
    IF OBJECT_ID(N'tari_utenti_sepi.UTENTI_ESECUZIONI', N'U') IS NULL
    BEGIN
        CREATE TABLE tari_utenti_sepi.UTENTI_ESECUZIONI
        (
            id_esecuzione UNIQUEIDENTIFIER NOT NULL,
            modalita VARCHAR(12) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
            avvio_utc DATETIME2(7) NOT NULL,
            lotto CHAR(8) COLLATE Latin1_General_100_CI_AS_SC NULL,
            fase VARCHAR(24) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
            lette BIGINT NOT NULL,
            validate BIGINT NOT NULL,
            caricate INT NULL,
            evidenza VARCHAR(16) COLLATE Latin1_General_100_CI_AS_SC NULL,
            codice TINYINT NULL,
            categoria VARCHAR(24) COLLATE Latin1_General_100_CI_AS_SC NULL,
            recupero VARCHAR(16) COLLATE Latin1_General_100_CI_AS_SC NULL,
            fine_utc DATETIME2(7) NULL,
            durata_ms BIGINT NOT NULL,
            scartate AS (lette - validate),

            -- Chiave del tentativo. Più GUID possono riferirsi allo stesso lotto.
            CONSTRAINT pk_UTENTI_ESECUZIONI PRIMARY KEY (id_esecuzione),
            -- Solo identificativi tecnici e fasi note, mai testo diagnostico libero.
            CONSTRAINT ck_UTENTI_ESECUZIONI_Contesto CHECK (
                modalita IN ('Manuale', 'Pianificata')
                AND (lotto IS NULL OR (lotto NOT LIKE '%[^0-9]%' AND TRY_CONVERT(DATE, lotto, 112) IS NOT NULL))
                AND fase IN ('Configurazione','Log','Connessione','Ricerca','Registro','Lettura',
                    'Validazione','IntegritaSorgente','Concorrenza','Caricamento','Integrita','Commit',
                    'Rollback','Rilascio','RegistroEsecuzioni','Fine')
                AND (categoria IS NULL OR categoria IN (fase, 'Lettura', 'Autorizzazione'))),
            -- Durata monotona, conteggi parziali ammessi anche sui lotti respinti.
            CONSTRAINT ck_UTENTI_ESECUZIONI_Conteggi CHECK (
                durata_ms >= 0 AND lette >= validate AND validate >= 0
                AND (caricate IS NULL OR caricate BETWEEN 0 AND validate)),
            -- Un tentativo aperto non implica né successo né rollback.
            CONSTRAINT ck_UTENTI_ESECUZIONI_Esito CHECK (
                (codice IS NULL AND fase IN ('Connessione','Registro','Caricamento') AND fine_utc IS NULL
                 AND caricate IS NULL AND evidenza IS NULL AND categoria IS NULL AND recupero IS NULL)
                OR (codice IS NOT NULL AND fine_utc IS NOT NULL AND evidenza IS NOT NULL AND recupero IS NOT NULL
                    AND ((codice = 0 AND fase = 'Fine' AND categoria IS NULL AND evidenza IN ('Confermata','GiaAcquisito'))
                      OR (codice = 1 AND fase <> 'Fine' AND categoria IS NOT NULL))
                    AND ((evidenza = 'Incerta' AND caricate IS NULL AND recupero = 'Verificare')
                      OR (evidenza = 'Confermata' AND lotto IS NOT NULL AND caricate IS NOT NULL
                          AND caricate > 0 AND caricate = validate AND recupero = 'NonRipetere')
                      OR (evidenza = 'GiaAcquisito' AND lotto IS NOT NULL AND caricate IS NOT NULL
                          AND caricate = 0 AND recupero = 'NonRipetere')
                      OR (evidenza = 'NonPubblicata' AND caricate IS NOT NULL AND caricate = 0
                          AND recupero IN ('Correggere','Riprovare','NonRipetere','Verificare')))))
        ) ON [PRIMARY];
    END;

    IF COL_LENGTH(N'tari_utenti_sepi.UTENTI_ESECUZIONI', N'id_esecuzione') IS NULL
       OR (SELECT COUNT(*) FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI_ESECUZIONI')
             AND name IN ('ck_UTENTI_ESECUZIONI_Contesto','ck_UTENTI_ESECUZIONI_Conteggi','ck_UTENTI_ESECUZIONI_Esito')
             AND is_disabled = 0 AND is_not_trusted = 0) <> 3
        THROW 51040, N'Registro esecuzioni incompatibile. Verificare con il DBA.', 1;

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.RegistraEsecuzione
            @scheda NVARCHAR(MAX),
            @ripristino BIT = 0,
            @idAtteso UNIQUEIDENTIFIER = NULL
        AS
        BEGIN
            SET NOCOUNT ON;
            SET XACT_ABORT ON;

            -- La transazione tecnica deve sopravvivere al rollback della pubblicazione.
            IF @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) <> 0
                THROW 51041, N''Il registro richiede una sessione in autocommit.'', 1;

            -- Il GRANT EXECUTE sullo schema non abilita il recupero amministrativo.
            IF @ripristino = 1 AND (
                ISNULL(HAS_PERMS_BY_NAME(N''tari_utenti_sepi.UTENTI_ESECUZIONI'', N''OBJECT'', N''INSERT''), 0) <> 1
                OR ISNULL(HAS_PERMS_BY_NAME(N''tari_utenti_sepi.UTENTI_ESECUZIONI'', N''OBJECT'', N''UPDATE''), 0) <> 1)
                THROW 51042, N''Ripristino riservato agli amministratori.'', 1;

            IF @scheda IS NULL OR DATALENGTH(@scheda) > 4096 OR ISJSON(@scheda, OBJECT) <> 1
                THROW 51043, N''Scheda esecuzione non valida.'', 1;

            -- I percorsi strict e il numero di proprietà escludono campi extra o duplicati.
            IF (SELECT COUNT(*) FROM OPENJSON(@scheda)) <> 14
               OR DATALENGTH(JSON_VALUE(@scheda, ''$.id_esecuzione'')) <> 72
               OR ISNULL(RIGHT(JSON_VALUE(@scheda, ''$.avvio_utc''),1),'''') <> ''Z''
               OR RIGHT(JSON_VALUE(@scheda, ''$.fine_utc''),1) <> ''Z''
                THROW 51043, N''Formato scheda esecuzione non valido.'', 1;

            DECLARE @dati TABLE (
                id_esecuzione UNIQUEIDENTIFIER NOT NULL, modalita VARCHAR(12) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
                avvio_utc DATETIME2(7) NOT NULL, lotto CHAR(8) COLLATE Latin1_General_100_CI_AS_SC NULL, fase VARCHAR(24) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
                lette BIGINT NOT NULL, validate BIGINT NOT NULL, caricate INT NULL, evidenza VARCHAR(16) COLLATE Latin1_General_100_CI_AS_SC NULL,
                codice TINYINT NULL, categoria VARCHAR(24) COLLATE Latin1_General_100_CI_AS_SC NULL, recupero VARCHAR(16) COLLATE Latin1_General_100_CI_AS_SC NULL, fine_utc DATETIME2(7) NULL, durata_ms BIGINT NOT NULL
            );
            INSERT @dati
            SELECT id_esecuzione, modalita, avvio_utc, lotto, fase, lette, validate, caricate,
                   evidenza, codice, categoria, recupero, fine_utc, durata_ms
            FROM OPENJSON(@scheda) WITH (
                id_esecuzione UNIQUEIDENTIFIER ''strict $.id_esecuzione'', modalita NVARCHAR(MAX) ''strict $.modalita'',
                avvio_utc DATETIME2(7) ''strict $.avvio_utc'', lotto NVARCHAR(MAX) ''strict $.lotto'',
                fase NVARCHAR(MAX) ''strict $.fase'', lette BIGINT ''strict $.lette'', validate BIGINT ''strict $.validate'',
                caricate INT ''strict $.caricate'', evidenza NVARCHAR(MAX) ''strict $.evidenza'',
                codice TINYINT ''strict $.codice'', categoria NVARCHAR(MAX) ''strict $.categoria'',
                recupero NVARCHAR(MAX) ''strict $.recupero'', fine_utc DATETIME2(7) ''strict $.fine_utc'',
                durata_ms BIGINT ''strict $.durata_ms''
            );

            IF @ripristino = 1 AND NOT EXISTS (SELECT 1 FROM @dati WHERE codice = 1 AND id_esecuzione = @idAtteso)
                THROW 51043, N''Esito locale o GUID non corrispondente.'', 1;

            BEGIN TRY
                BEGIN TRANSACTION;
                DECLARE @id UNIQUEIDENTIFIER = (SELECT id_esecuzione FROM @dati);
                IF NOT EXISTS (SELECT 1 FROM tari_utenti_sepi.UTENTI_ESECUZIONI WITH (UPDLOCK,HOLDLOCK)
                               WHERE id_esecuzione = @id)
                BEGIN
                    -- Il servizio può solo aprire un nuovo tentativo, mai creare un esito isolato.
                    INSERT tari_utenti_sepi.UTENTI_ESECUZIONI
                        (id_esecuzione, modalita, avvio_utc, lotto, fase, lette, validate, caricate,
                         evidenza, codice, categoria, recupero, fine_utc, durata_ms)
                    SELECT * FROM @dati
                    WHERE @ripristino = 1 OR (codice IS NULL AND fase = ''Connessione'' AND lotto IS NULL);
                END
                ELSE
                BEGIN
                    -- Vietati i cambi di identità, lotto e conteggi già validati.
                    -- Dopo un successo è ammesso solo il guasto del log conclusivo.
                    UPDATE r SET lotto = d.lotto, fase = d.fase, lette = d.lette, validate = d.validate,
                        caricate = d.caricate, evidenza = d.evidenza, codice = d.codice, categoria = d.categoria,
                        recupero = d.recupero, fine_utc = d.fine_utc, durata_ms = d.durata_ms
                    FROM tari_utenti_sepi.UTENTI_ESECUZIONI r JOIN @dati d ON r.id_esecuzione = d.id_esecuzione
                    WHERE r.modalita = d.modalita AND r.avvio_utc = d.avvio_utc AND r.durata_ms <= d.durata_ms
                      AND (r.lotto IS NULL OR r.lotto = d.lotto)
                      AND (r.fase <> ''Caricamento'' OR (r.lette = d.lette AND r.validate = d.validate))
                      AND ((r.codice IS NULL AND (d.codice = 1
                            OR (r.fase = ''Connessione'' AND d.fase = ''Registro'' AND d.lotto IS NOT NULL)
                            OR (r.fase = ''Registro'' AND d.fase = ''Caricamento'' AND d.lette = d.validate AND d.lette > 0)
                            OR (d.codice = 0 AND (r.fase = ''Caricamento'' OR (r.fase = ''Registro'' AND d.evidenza = ''GiaAcquisito'')))))
                        OR (@ripristino = 0 AND r.codice = 0 AND d.codice = 1 AND d.categoria = ''Log''
                            AND r.evidenza = d.evidenza AND r.caricate = d.caricate
                            AND r.lette = d.lette AND r.validate = d.validate));
                END;

                -- Accettare una ripetizione identica, rifiutare i conflitti e le alterazioni da trigger.
                IF EXISTS (SELECT * FROM @dati EXCEPT
                    SELECT id_esecuzione, modalita, avvio_utc, lotto, fase, lette, validate, caricate,
                           evidenza, codice, categoria, recupero, fine_utc, durata_ms
                    FROM tari_utenti_sepi.UTENTI_ESECUZIONI WHERE id_esecuzione = @id)
                    THROW 51044, N''Esito assente, discordante o transizione non consentita.'', 1;

                COMMIT TRANSACTION;
                SELECT 1;
            END TRY
            BEGIN CATCH
                IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
                THROW;
            END CATCH;
        END;';

    -- P2.02. Testi fissi, senza SQL costruito con valori del chiamante.
    -- Il proprietario risolve i metadati invisibili al ruolo e può eseguire il reseed.
    -- Le normali letture e scritture usano la catena di proprietà dello schema.
    -- Contratto P2.04. Rifiutare i binari precedenti prima di avviare il caricamento.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.VerificaInstallazione
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            SELECT CASE WHEN OBJECT_ID(N''tari_utenti_sepi.UTENTI'', N''U'') IS NOT NULL
                             AND OBJECT_ID(N''tari_utenti_sepi.UTENTI_AGGIORNAMENTI'', N''U'') IS NOT NULL
                             AND OBJECT_ID(N''tari_utenti_sepi.UTENTI_ESECUZIONI'', N''U'') IS NOT NULL
                             AND OBJECT_ID(N''tari_utenti_sepi.RegistraEsecuzione'', N''P'') IS NOT NULL
                        THEN 204 ELSE 0 END;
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

    -- Array di righe da 30 valori e progressivo nell'ordine fissato da BatchUtenze.
    -- Ogni riga omette i nomi dei campi per ridurre i byte trasmessi. Nessun tipo tabellare
    -- da autorizzare con REFERENCES. Il testo passa per nvarchar(max) per non
    -- troncare in OPENJSON prima che intervengano le colonne di destinazione.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.CaricaStaging
            @righe nvarchar(max), @esecuzione uniqueidentifier
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            IF ISNULL(ISJSON(@righe, ARRAY), 0) <> 1
                THROW 51011, N''Batch non valido.'', 1;
            IF (SELECT COUNT_BIG(*) FROM OPENJSON(@righe)) NOT BETWEEN 1 AND 10000
                THROW 51011, N''Numero di righe del batch non valido.'', 1;

            IF OBJECT_ID(N''tempdb..#UtenzeSepi'') IS NULL OR @esecuzione IS NULL
                THROW 51014, N''Staging non disponibile.'', 1;

            INSERT INTO #UtenzeSepi (
                progressivo, id_esecuzione, id_transazione,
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
                progressivo, @esecuzione, CURRENT_TRANSACTION_ID(),
                codice_soggetto, cognome_denominazione, nome, codice_fiscale,
                partita_iva, indirizzo_residenza, comune_residenza, cap_residenza,
                provincia_residenza, ui, specie, denominazione_via,
                civico, bis, cap_ui, domestica_non_domestica,
                data_inizio_occupazione, data_fine_occupazione, codice_tessera, tessera_piattaforma,
                codice_via, categoria, sub_categoria, descrizione_categoria,
                foglio, numero, subalterno, ncf,
                fonte_aggiornamento_ncf, superficie
            FROM OPENJSON(@righe) WITH (
                codice_soggetto nvarchar(max) ''strict $[0]'',
                cognome_denominazione nvarchar(max) ''strict $[1]'',
                nome nvarchar(max) ''strict $[2]'',
                codice_fiscale nvarchar(max) ''strict $[3]'',
                partita_iva nvarchar(max) ''strict $[4]'',
                indirizzo_residenza nvarchar(max) ''strict $[5]'',
                comune_residenza nvarchar(max) ''strict $[6]'',
                cap_residenza nvarchar(max) ''strict $[7]'',
                provincia_residenza nvarchar(max) ''strict $[8]'',
                ui nvarchar(max) ''strict $[9]'',
                specie nvarchar(max) ''strict $[10]'',
                denominazione_via nvarchar(max) ''strict $[11]'',
                civico nvarchar(max) ''strict $[12]'',
                bis nvarchar(max) ''strict $[13]'',
                cap_ui nvarchar(max) ''strict $[14]'',
                domestica_non_domestica nvarchar(max) ''strict $[15]'',
                data_inizio_occupazione date ''strict $[16]'',
                data_fine_occupazione date ''strict $[17]'',
                codice_tessera nvarchar(max) ''strict $[18]'',
                tessera_piattaforma nvarchar(max) ''strict $[19]'',
                codice_via nvarchar(max) ''strict $[20]'',
                categoria nvarchar(max) ''strict $[21]'',
                sub_categoria nvarchar(max) ''strict $[22]'',
                descrizione_categoria nvarchar(max) ''strict $[23]'',
                foglio nvarchar(max) ''strict $[24]'',
                numero nvarchar(max) ''strict $[25]'',
                subalterno nvarchar(max) ''strict $[26]'',
                ncf smallint ''strict $[27]'',
                fonte_aggiornamento_ncf nvarchar(max) ''strict $[28]'',
                superficie decimal(10,2) ''strict $[29]'',
                progressivo int ''strict $[30]''
            );
        END;';

    -- La chiave primaria rende univoco il progressivo. N posizioni comprese
    -- tra 1 e N devono appartenere al tentativo e alla transazione correnti.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.VerificaStaging
            @esecuzione uniqueidentifier, @attese int
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.RichiediBlocco;
            IF OBJECT_ID(N''tempdb..#UtenzeSepi'') IS NULL OR @esecuzione IS NULL OR ISNULL(@attese, 0) <= 0
                THROW 51014, N''Staging non disponibile.'', 1;

            DECLARE @presenti bigint, @valide bigint, @transazione bigint = CURRENT_TRANSACTION_ID();
            SELECT @presenti = COUNT_BIG(*),
                   @valide = COUNT_BIG(CASE WHEN progressivo BETWEEN 1 AND @attese
                        AND id_esecuzione = @esecuzione AND id_transazione = @transazione THEN 1 END)
            FROM #UtenzeSepi;
            IF @presenti <> @attese OR @valide <> @attese
                THROW 51015, N''Staging incompleto o incoerente.'', 1;
        END;';

    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.PreparaCaricamento
            @esecuzione uniqueidentifier, @attese int
        WITH EXECUTE AS OWNER
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.VerificaStaging @esecuzione, @attese;
            DELETE FROM tari_utenti_sepi.UTENTI WITH (TABLOCKX);
            DBCC CHECKIDENT (N''tari_utenti_sepi.UTENTI'', RESEED, 0) WITH NO_INFOMSGS;
        END;';

    -- Un solo comando per la copia finale. I trigger osservano i medesimi
    -- gruppi del CSV anche se cambia il piano di esecuzione.
    EXEC sys.sp_executesql N'
        CREATE OR ALTER PROCEDURE tari_utenti_sepi.InserisciUtenze
            @esecuzione uniqueidentifier, @attese int
        AS
        BEGIN
            SET NOCOUNT ON;
            EXEC tari_utenti_sepi.VerificaStaging @esecuzione, @attese;
            DECLARE @inizio bigint = 1, @fine bigint;
            WHILE @inizio <= @attese
            BEGIN
                SET @fine = CASE WHEN @inizio + 9999 < @attese THEN @inizio + 9999 ELSE @attese END;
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
                FROM #UtenzeSepi
                WHERE progressivo BETWEEN @inizio AND @fine
                ORDER BY progressivo;
                IF @@ROWCOUNT <> @fine - @inizio + 1
                    THROW 51016, N''Gruppo di pubblicazione incompleto.'', 1;
                SET @inizio = @fine + 1;
            END;
            DROP TABLE #UtenzeSepi;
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
                    N'VerificaInstallazione', N'RegistraEsecuzione', N'GiaAcquisito', N'AcquisisciBlocco', N'RichiediBlocco',
                    N'CercaLotto', N'VerificaSchema', N'UltimaCardinalita', N'ContaUtenti',
                    N'CaricaStaging', N'VerificaStaging',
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
    PRINT N'Procedure e ruolo di caricamento predisposti.';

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
