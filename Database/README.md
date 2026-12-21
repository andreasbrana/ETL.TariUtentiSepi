# Database – ETL TARI Utenti SEPi

## 1. Introduzione

Questa cartella contiene gli script SQL che predispongono il database per **ETL.TariUtentiSepi**, l'applicativo dedicato all'acquisizione e all'aggiornamento dei dati delle utenze della Tassa sui Rifiuti (TARI) del Comune di Pisa gestite da SEPi.

Lo schema dedicato `tari_utenti_sepi` separa gli oggetti applicativi dalle altre strutture presenti nello stesso database.

## 2. Requisiti di sistema

| Requisito | Specifica |
|---|---|
| DBMS | Microsoft SQL Server |
| Versione minima | SQL Server 2022 (16.x) |
| Livello di compatibilità minimo | 160 |
| Collation delle colonne testuali | `Latin1_General_100_CI_AS_SC` |
| Linguaggio | Transact-SQL (T-SQL) |
| Schema | `tari_utenti_sepi` |
| Proprietario dello schema | `dbo` |
| Filegroup di destinazione | `PRIMARY` |

SQL Server 2022 (16.x) con livello di compatibilità 160 costituisce la baseline tecnologica di riferimento per progettazione, sviluppo e collaudo. Gli script ammettono versioni del motore pari o superiori a SQL Server 2022 e livelli di compatibilità pari o superiori a 160. L'utilizzo di versioni successive del motore o di livelli di compatibilità superiori è subordinato alla verifica della compatibilità funzionale e prestazionale dell'applicazione e all'approvazione del DBA. Se i requisiti di versione o compatibilità non sono soddisfatti, l'esecuzione si interrompe senza modificare la configurazione del database o dell'istanza.

## 3. Organizzazione della cartella

```text
Database/
├── DDL/
│   ├── CreazioneSchema.sql
│   ├── CreazioneTabelle.sql
│   └── CreazioneStoredProcedure.sql
├── Migrazioni/
│   ├── P0.05-bis.sql
│   ├── P0.09.sql
│   └── P0.09-bis.sql
└── README.md
```

La cartella `DDL` (Data Definition Language) contiene gli script per la definizione degli oggetti del database.

| File | Descrizione |
|---|---|
| [CreazioneSchema.sql](DDL/CreazioneSchema.sql) | Crea lo schema applicativo e la relativa proprietà estesa. |
| [CreazioneTabelle.sql](DDL/CreazioneTabelle.sql) | Crea tabelle, chiavi primarie, indici, vincoli e proprietà estese. |
| [CreazioneStoredProcedure.sql](DDL/CreazioneStoredProcedure.sql) | Crea `UTENTI_ESECUZIONI` se assente, installa le 16 procedure e configura il ruolo ETL con il solo `EXECUTE` sullo schema. |
| [P0.05-bis.sql](Migrazioni/P0.05-bis.sql) | Aggiunge l'identificativo del tentativo ai database esistenti. |
| [P0.09.sql](Migrazioni/P0.09.sql) | Aggiorna tipi e vincoli di `UTENTI` solo a tabella vuota. |
| [P0.09-bis.sql](Migrazioni/P0.09-bis.sql) | Analizza lo snapshot testuale e, su richiesta, converte le quattro colonne con `UTENTI` popolata. |

## 4. Modello dei dati

### 4.1 UTENTI

La tabella `[tari_utenti_sepi].[UTENTI]` raccoglie i dati delle utenze TARI acquisiti dal gestionale SEPi.

Le informazioni comprendono:

- Identificativi, dati anagrafici e fiscali dei contribuenti.
- Indirizzi di residenza o sede legale.
- Identificativi, indirizzi e riferimenti catastali delle unità immobiliari.
- Tipologia e classificazione tariffaria delle utenze.
- Date di inizio e fine occupazione.
- Identificativi delle tessere per il conferimento dei rifiuti.
- Numero dei componenti familiari (NCF) e fonte dell'aggiornamento.
- Superficie imponibile.

| Proprietà | Valore |
|---|---|
| Numero di colonne | 31 |
| Chiave primaria clustered | `pk_UTENTI` su `id` |
| Generazione identificativo | `int IDENTITY(1,1)` |
| Indice secondario | `ix_UTENTI_Codice_Fiscale` su `codice_fiscale` |
| Tipo di indice secondario | Nonclustered, non univoco |

La chiave `id` identifica il record nel database. Per identificare le utenze nel gestionale SEPi occorre fare riferimento ai dati della sorgente.

| Colonna | Tipo SQL | Valori ammessi |
|---|---|---|
| `ncf` | `smallint NULL` | Da 1 a 32 767 oppure `NULL` |
| `superficie` | `decimal(10,2) NULL` | Da 0,01 a 99 999 999,99 m² oppure `NULL` |
| `data_inizio_occupazione` | `date NOT NULL` | Data obbligatoria |
| `data_fine_occupazione` | `date NULL` | Data uguale o successiva all'inizio oppure `NULL` |

I vincoli `ck_UTENTI_ncf`, `ck_UTENTI_superficie` e `ck_UTENTI_date_occupazione` valgono anche per gli inserimenti diretti. `InserisciUtenze` trasferisce dallo [staging locale](../Documentazione/P2.03/README.md) intervalli di massimo 10.000 righe ordinate per progressivo con `INSERT … SELECT` e colonne esplicite. SQL Server applica i vincoli, mantiene i valori `NULL` e attiva i trigger di inserimento. La colonna `fonte_aggiornamento_ncf` rimane `nvarchar(32) NULL`. La [normalizzazione della fonte](../README.md#p009--fonte-aggiornamento-ncf) è indipendente dal valore di `ncf`. La migrazione P0.09 lascia invariata la colonna della fonte.

Le colonne `foglio`, `numero` (particella) e `subalterno` restano `nvarchar(8) NULL`. Il parser applica la [normalizzazione degli identificativi catastali](../README.md#p009--identificativi-catastali) prima di verificare la lunghezza. La migrazione P0.09 non modifica queste tre colonne.

### 4.2 UTENTI_AGGIORNAMENTI

La tabella `[tari_utenti_sepi].[UTENTI_AGGIORNAMENTI]` registra i lotti di aggiornamento elaborati dal processo ETL.

| Colonna | Tipo | Ammette NULL | Descrizione |
|---|---|---|---|
| `aggiornamento` | `char(8)` | No | Identificativo univoco del lotto. |
| `cardinalita` | `int` | Sì | Numero di record elaborati o caricati. |
| `data_ora` | `datetime2(7)` | No | Data e ora di registrazione del lotto. |
| `id_esecuzione` | `uniqueidentifier` | Sì | GUID del tentativo di pubblicazione. Le registrazioni storiche restano a `NULL`. |

La chiave primaria clustered `pk_UTENTI_AGGIORNAMENTI` impedisce di registrare due lotti con lo stesso valore di `aggiornamento`. L'ETL valida le date dei lotti nel formato `yyyyMMdd` e ne usa l'ordine cronologico per evitare di sovrascrivere uno snapshot più recente. La tabella non verifica la validità della data contenuta nel codice.

Il vincolo `df_UTENTI_AGGIORNAMENTI_data_ora` assegna a `data_ora` il valore di `SYSDATETIME()` quando la colonna viene omessa in fase di inserimento.

### 4.3 UTENTI_ESECUZIONI

Il [registro tecnico](../Documentazione/P2.04/README.md) usa `id_esecuzione` come chiave primaria. Il lotto può mancare o ripetersi. Nessuna chiave esterna impone l’esistenza di una pubblicazione o lega la sua conservazione a quella dei tentativi.

| Campi | Contenuto |
|---|---|
| `id_esecuzione`, `modalita`, `avvio_utc`, `lotto` | GUID, modalità, avvio UTC e data del lotto se nota |
| `fase`, `lette`, `validate`, `scartate`, `durata_ms` | Ultima fase comunicata, conteggi, differenza calcolata e durata monotona |
| `fine_utc`, `codice`, `categoria`, `recupero` | Chiusura, esito `0` o `1`, categoria in errore e azione consigliata |
| `evidenza`, `caricate` | Esito della pubblicazione e righe confermate. Entrambi nulli se la registrazione è aperta. Con `Incerta` il conteggio resta nullo. |

`RegistraEsecuzione` scrive una scheda per volta. Le sessioni tecniche sono separate dalla transazione sullo snapshot. Il vincolo `ck_UTENTI_ESECUZIONI_Esito` impedisce, fra l’altro, un successo con esito incerto e una conferma di pubblicazione con zero righe. Le verifiche di coerenza e i permessi di recupero vengono applicati anche ai file locali.

## 5. Convenzioni di denominazione

| Oggetto | Convenzione | Esempio |
|---|---|---|
| Schema | Minuscolo con separatore `_` | `tari_utenti_sepi` |
| Tabella | Maiuscolo con separatore `_` | `UTENTI_AGGIORNAMENTI` |
| Colonna | Minuscolo con separatore `_` | `codice_fiscale` |
| Chiave primaria | Prefisso `pk_` | `pk_UTENTI` |
| Indice | Prefisso `ix_` | `ix_UTENTI_Codice_Fiscale` |
| Vincolo di controllo | Prefisso `ck_` | `ck_UTENTI_ncf` |
| Vincolo di default | Prefisso `df_` | `df_UTENTI_AGGIORNAMENTI_data_ora` |

## 6. Collation

Tutte le colonne testuali dello schema `tari_utenti_sepi` usano `Latin1_General_100_CI_AS_SC`. La regola si applica alle 26 colonne `nvarchar` di `UTENTI`, alla chiave `aggiornamento` di `UTENTI_AGGIORNAMENTI` e alle sei colonne testuali di `UTENTI_ESECUZIONI`.

- `CI` non distingue maiuscole e minuscole nei confronti, anche per `codice_fiscale` e per la chiave primaria `aggiornamento`. Non altera il testo memorizzato.
- `AS` distingue le lettere accentate da quelle senza accento.
- `SC` supporta i caratteri Unicode supplementari nelle colonne `nvarchar`.

La collation è dichiarata esplicitamente nelle definizioni delle colonne, indipendentemente da quella predefinita del database. Non è prevista alcuna modifica della collation predefinita del database o dell'istanza.

Lo script di creazione applica la collation alle nuove tabelle. Per le installazioni esistenti serve una migrazione dedicata, previa verifica delle dipendenze (in particolare la chiave primaria di `UTENTI_AGGIORNAMENTI` e l'indice sul codice fiscale). Prima di ricreare la chiave primaria, verificare che i codici di aggiornamento restino univoci secondo le nuove regole di confronto: valori distinti solo per maiuscole e minuscole non sono più distinti dalla chiave.

## 7. Installazione

### 7.1 Prerequisiti

Creare o selezionare il database di destinazione e verificare versione e compatibilità con la query della sezione 8.1. Utilizzare un account autorizzato a creare gli oggetti e a definirne le proprietà estese. Gli script operano sul database corrente e non contengono istruzioni `USE`.

### 7.2 Ordine di esecuzione

| Ordine | Script | Dipendenze |
|---|---|---|
| 1 | [CreazioneSchema.sql](DDL/CreazioneSchema.sql) | Database di destinazione |
| 2 | [CreazioneTabelle.sql](DDL/CreazioneTabelle.sql) | Schema `tari_utenti_sepi` |
| 3 | [CreazioneStoredProcedure.sql](DDL/CreazioneStoredProcedure.sql) | Tabelle `UTENTI` e `UTENTI_AGGIORNAMENTI` |

Eseguire gli script singolarmente e verificare ciascun esito. I primi due sono riservati alle nuove installazioni. Il terzo è ripetibile e va eseguito anche negli [aggiornamenti a P2.04](#77-privilegi-di-esecuzione-p202).

### 7.3 Impostazioni di sessione

```sql
SET NOCOUNT ON;
SET XACT_ABORT ON;
```

`NOCOUNT ON` disabilita i messaggi sul numero di righe interessate dalle singole istruzioni. `XACT_ABORT ON` imposta l'annullamento dell'intera transazione per gli errori di esecuzione soggetti a questa opzione.

### 7.4 Gestione delle transazioni e degli errori

Ogni script apre una transazione nel blocco `TRY` e la conferma con `COMMIT TRANSACTION`. In caso di errore, il blocco `CATCH` verifica lo stato con `XACT_STATE()`, esegue il rollback se la transazione è ancora aperta e propaga l'errore originale con `THROW`.

L'atomicità riguarda il singolo script. Se la creazione delle tabelle fallisce, lo schema già creato e confermato dallo script precedente rimane nel database.

### 7.5 Codici di errore personalizzati

| Codice | Descrizione |
|---:|---|
| `51000` | Requisiti di sistema o dipendenze applicative non soddisfatti. |
| `51001` | Colonna `id_esecuzione` incompatibile con P0.05-bis. |
| `51002` | Presenza di oggetti rilevati dai controlli di prima installazione. |
| `51003` | Transazione di caricamento mancante o non confermabile. |
| `51004` | Blocco applicativo della transazione mancante o non disponibile. |
| `51005` | Nome del ruolo di esecuzione già assegnato a un altro tipo di principal. |
| `51006` | Percorso errato per il numero di righe di `UTENTI`. P0.09 richiede la tabella vuota e P0.09-bis converte solo una tabella popolata. |
| `51007` | Schema incompatibile, già convertito nel caso di P0.09-bis, o trigger DML attivi durante la conversione. |
| `51008` | Ultimo caricamento assente, senza cardinalità o con un conteggio diverso da `UTENTI`. |
| `51009` | Almeno una riga storica incompatibile. Consultare il riepilogo in modalità diagnostica. |
| `51010` | Conteggio, ID o valori non riconciliati durante la migrazione. |
| `51011` | Parametro JSON non valido o batch fuori dall’intervallo da 1 a 10.000 righe. |
| `51012` | Modulo eseguibile estraneo nello schema dedicato. |
| `51013` | Ulteriore concessione al ruolo ETL sullo schema o sui suoi oggetti. |
| `51014` | Staging assente, GUID mancante o cardinalità attesa non valida. |
| `51015` | Numero di righe, progressivi, GUID o transazione dello staging incoerenti. |
| `51016` | Gruppo incompleto durante il passaggio dallo staging a `UTENTI`. |
| `51040` | Struttura o vincoli del registro delle esecuzioni incompatibili. |
| `51041` | Sessione del registro già in transazione o con transazioni implicite. |
| `51042` | Account privo dei permessi amministrativi richiesti per il recupero. |
| `51043` | Scheda, codice di esito locale o GUID atteso non valido. |
| `51044` | Scrittura del registro non confermata o in conflitto con lo stato esistente. |

Gli errori nativi di SQL Server mantengono il proprio codice identificativo.

### 7.6 Aggiornamento P0.05-bis

Per un database creato prima di P0.05-bis, incluso quello di `v1.1.0-alpha.2`, usare [P0.05-bis.sql](Migrazioni/P0.05-bis.sql). La prima installazione contiene già la colonna.

1. Fermare le esecuzioni ETL e selezionare in SSMS il database di destinazione con un account abilitato alla modifica dello schema.
2. Eseguire la migrazione. Lo script aggiunge `id_esecuzione uniqueidentifier NULL` e la proprietà descrittiva. Non riscrive le registrazioni precedenti. È ripetibile e segnala eventuali tipi incompatibili.
3. Verificare che la query seguente restituisca una sola riga con tipo `uniqueidentifier` e `is_nullable = 1`. Riavviare l'ETL aggiornato dopo la verifica.

```sql
SELECT name, TYPE_NAME(user_type_id) AS tipo, is_nullable
FROM sys.columns
WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI_AGGIORNAMENTI')
  AND name = N'id_esecuzione';
```

L'ETL verifica la colonna prima di cancellare lo snapshot senza modificare lo schema applicativo. La sola aggiunta di `id_esecuzione` è compatibile con il binario precedente. P0.09 richiede invece di allineare schema e binario. Rimuoverla farebbe perdere gli identificativi già raccolti.

### 7.7 Privilegi di esecuzione (P2.02)

L’account del servizio deve potersi connettere al database. Il suo **unico privilegio sullo schema applicativo** proviene da questo comando incluso in [CreazioneStoredProcedure.sql](DDL/CreazioneStoredProcedure.sql).

```sql
GRANT EXECUTE ON SCHEMA::tari_utenti_sepi TO etl_tari_caricamento;
```

Il ruolo consente di sostituire l’intero snapshot attraverso le procedure. Riservarlo al servizio. Il blocco esclusivo coordina i processi, ma un titolare del ruolo può aprire una transazione e chiamare le procedure. Il DBA mantiene il controllo dello schema, delle procedure e dei trigger. Anche **i futuri moduli eseguibili** nello schema ricevono implicitamente `EXECUTE`. Tenere separati i moduli amministrativi.

#### Installazione e aggiornamento a P2.04

[Lo staging](../Documentazione/P2.03/README.md) usa una tabella temporanea locale per sessione. La [definizione](../ETL.TariUtentiSepi/Classi/StagingUtenze.sql) è incorporata nell’eseguibile. Non eseguirla come script di installazione. Verificare su un ambiente di prova con l'identità di servizio che sia consentito l’uso delle temporanee locali e che `tempdb` disponga dello spazio necessario. Nessuna concessione di `CREATE TABLE` nel database applicativo. Non concedere diritti di monitoraggio al servizio.

1. Sospendere lo scheduler, attendere la fine delle esecuzioni e verificare l’ultimo lotto, GUID e conteggio con un account di controllo autorizzato. Predisporre il ripristino secondo le procedure del DBA.
2. Per una nuova installazione seguire l’ordine del §7. Per un aggiornamento lasciare intatte le due tabelle. Verificare che siano già presenti `id_esecuzione` e i quattro campi tipizzati di P0.09. Per schemi più vecchi completare prima le migrazioni applicabili (§7.6, §7.8 o §7.9).
3. Come DBA, nel database applicativo, eseguire per intero [CreazioneStoredProcedure.sql](DDL/CreazioneStoredProcedure.sql). In una transazione lo script crea `UTENTI_ESECUZIONI` se assente, crea o aggiorna le procedure e il ruolo, revoca al ruolo `SELECT` e `INSERT` sulle due tabelle e il precedente `EXECUTE` puntuale su `PreparaCaricamento`, poi concede `EXECUTE` sullo schema. Non cambia dati, utenti né appartenenze. Se rileva un modulo estraneo o ulteriori concessioni al ruolo sullo schema o sui suoi oggetti, annulla l’installazione. Esaminare la causa prima di rieseguire lo script.
4. Per un nuovo utente di database già associato al login Windows o SQL, sostituire il nome nell’esempio ed eseguire `ALTER ROLE etl_tari_caricamento ADD MEMBER [utente_etl];`. Verificare anche i permessi diretti, i gruppi Windows, `public`, gli altri ruoli e i privilegi a livello di database e server. Lo script non elimina questi accessi. Escludere diritti di proprietà, amministrazione, lettura e scrittura diretta e `REFERENCES`.
5. Predisporre la cartella locale e gli accessi secondo le [istruzioni di recupero](../Documentazione/P2.04/README.md#appoggio-locale-e-recupero-amministrativo). Configurare separatamente gli operatori autorizzati alla consultazione e gli amministratori. La politica dell’ente regola conservazione e cancellazione.
6. Distribuire l’eseguibile [P2.04](../Documentazione/P2.04/README.md) con le sue dipendenze. L’INI di alpha.7 resta valido. Verificare i permessi effettivi e seguire il [collaudo con l’account del servizio](../README.md#p105--rinnovo-e-verifica-con-laccount-di-servizio) prima di riattivare lo scheduler.

**In caso di errore** mantenere sospesi i lanci. Se il DDL fallisce, controllare che le modifiche siano state annullate. Se è stato applicato, usare un pacchetto compatibile con queste procedure e il solo `EXECUTE`. Alpha.7 richiedeva accesso diretto alle tabelle e il solo ripristino del vecchio eseguibile fallirebbe. Non ampliare i privilegi per riavviarlo. Verificare l’ultimo esito con il DBA prima di riprovare. Ripristinare il software non annulla un lotto già confermato.

#### Ritorno a P2.03

A scheduler fermo, attendere il rilascio delle sessioni, riconciliare i tentativi aperti e conservare gli esiti locali. Il DBA salva le definizioni correnti. Il [DDL di P2.03](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/c583fda8b64d63ce93659983df4e32e91855e8c2/Database/DDL/CreazioneStoredProcedure.sql) rifiuta i moduli estranei. In una transazione dedicata rimuovere soltanto la procedura `tari_utenti_sepi.RegistraEsecuzione` ed eseguire il DDL precedente. Confermare solo dopo il riscontro del contratto `203` e del solo privilegio `EXECUTE`. Conservare la tabella dei tentativi. Ripristinare il binario dello stesso commit. P2.03 non registra i nuovi tentativi, quindi concordare la ripresa con il responsabile prima di riattivare lo scheduler.

#### P1.05 – Verifica dei privilegi effettivi

Durante il [rinnovo delle credenziali](../README.md#p105--rinnovo-e-verifica-con-laccount-di-servizio) aprire una nuova sessione sul database di destinazione con l’identità dell’ETL.

```sql
SELECT permission_name FROM sys.fn_my_permissions(N'tari_utenti_sepi', N'SCHEMA');
EXEC tari_utenti_sepi.VerificaInstallazione;
```

Attesi un solo permesso `EXECUTE` e il risultato `204` per P2.04. I valori `203` e `1` identificano P2.03 e P2.02. Verificare insieme versione dell’eseguibile e procedure in caso di disallineamento. La verifica dello schema da sola non esclude concessioni sui singoli oggetti. Il DBA deve verificare separatamente anche quelle su tabelle e colonne. La mancata visibilità di un oggetto nei metadati dell’account ETL non prova l’assenza di tutti i permessi. Nel database isolato il [collaudo](../Tests/P0.04-bis/Sicurezza.cs) richiede anche il rifiuto delle operazioni dirette sulle tre tabelle.

```sql
SELECT CONVERT(nvarchar(40), CONNECTIONPROPERTY('auth_scheme')) AS metodo,
       IS_SRVROLEMEMBER('sysadmin') AS amministratore,
       IS_ROLEMEMBER('etl_tari_caricamento') AS ruolo_etl,
       IS_ROLEMEMBER('db_owner') AS proprietario,
       IS_ROLEMEMBER('db_ddladmin') AS ddl,
       IS_ROLEMEMBER('db_datareader') AS lettura_generale,
       IS_ROLEMEMBER('db_datawriter') AS scrittura_generale,
       HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE') AS creazione_tabelle;
```

Attesi `SQL` per il login SQL o un metodo integrato per Windows, `ruolo_etl = 1` e tutti gli altri indicatori a zero. Verificare localmente anche la corrispondenza di `ORIGINAL_LOGIN()` con l’identità prevista. In presenza di un valore `NULL` o inatteso chiedere al DBA di verificare login, utente di database, gruppi, ruoli e permessi effettivi prima della ripresa.

Il [collaudo automatico](../Tests/P0.04-bis/README.md#p105--credenziali-e-privilegi-sql-server) simula dinieghi di esecuzione nel database temporaneo. In esercizio i controlli SQL riportati qui sono di sola lettura. Evitare modifiche di prova ai permessi o al certificato operativo.

### 7.8 Aggiornamento P0.09

Le installazioni nuove usano direttamente il DDL aggiornato. Per lo schema testuale di `v1.1.0-alpha.4`, fermare l'ETL e verificare il database di destinazione e la presenza di righe.

```sql
SELECT DB_NAME() AS database_corrente, COUNT_BIG(*) AS righe
FROM tari_utenti_sepi.UTENTI;
```

**Se sono presenti righe, passare al [§7.9](#79-aggiornamento-p009-bis).** Non svuotare la tabella per aggirare il controllo. Il registro conserva l'identità dei lotti elaborati e il rilancio di un lotto già registrato non ripopola la tabella.

Con tabella vuota, eseguire [P0.09.sql](Migrazioni/P0.09.sql) con un account abilitato alla modifica del DDL. Nella stessa transazione lo script ripete il controllo con blocco esclusivo, modifica i quattro tipi, aggiunge i tre vincoli e aggiorna le descrizioni. Non cambia `UTENTI_AGGIORNAMENTI`. Lo script è ripetibile finché `UTENTI` rimane vuota. In caso di errore esegue il rollback.

Verificare i quattro tipi e la nullabilità secondo la sezione 4.1. Per i tre vincoli attesi verificare la definizione e che `is_disabled` e `is_not_trusted` siano entrambi zero.

```sql
SELECT name, TYPE_NAME(user_type_id) AS tipo, [precision], [scale], is_nullable
FROM sys.columns
WHERE object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
  AND name IN (N'ncf', N'superficie', N'data_inizio_occupazione', N'data_fine_occupazione');

SELECT name, definition, is_disabled, is_not_trusted
FROM sys.check_constraints
WHERE parent_object_id = OBJECT_ID(N'tari_utenti_sepi.UTENTI')
  AND name IN (N'ck_UTENTI_ncf', N'ck_UTENTI_superficie', N'ck_UTENTI_date_occupazione');
```

Riavviare solo il binario aggiornato. Per i nuovi lotti l'ETL verifica i tipi e la nullabilità prima di invocare `PreparaCaricamento`. In caso di schema incompatibile restituisce codice `1` e mantiene entrambe le tabelle invariate.

### 7.9 Aggiornamento P0.09-bis

Usare [P0.09-bis.sql](Migrazioni/P0.09-bis.sql) per `UTENTI` popolata con le colonne testuali di `v1.1.0-alpha.4`. La procedura conserva la tabella, gli ID, le altre colonne e tutte le registrazioni dei lotti. Non rilegge il CSV e non può ricostruire la grafia che il vecchio parser aveva già eliminato.

#### Preparazione e diagnosi

1. Sospendere le esecuzioni manuali e pianificate. Verificare istanza e database in SSMS, predisporre un backup protetto e collaudare la procedura su una copia ripristinata. Stimare tempi, spazio per il log transazionale e `tempdb` sui volumi effettivi.
2. In una sessione dedicata, senza transazioni aperte o implicite, eseguire **l'intero script** lasciando `DECLARE @applica bit = 0;`. Per la diagnosi bastano i permessi di lettura sulle due tabelle. Lo script usa il blocco applicativo dell'ETL e mantiene i blocchi di lettura durante il confronto.
3. Controllare l'unica riga di riepilogo. La diagnosi non scrive nelle tabelle applicative. Non restituisce valori originali o identificativi.

| Campo | Interpretazione |
|---|---|
| `applicata` | `0` per la diagnosi, `1` dopo la conferma della conversione. |
| `righe`, `righe_ultimo_caricamento` | Numero di utenti e cardinalità dell'ultimo caricamento ordinato per `data_ora DESC, aggiornamento DESC`, come nel controllo ETL. |
| `riscontro_registro` | Solo `coincidente` permette la conversione. Con `registro_vuoto`, `cardinalita_assente` o `discordante` verificare lo storico dei caricamenti. La parità dei conteggi da sola non certifica il contenuto. |
| `righe_incompatibili` | Deve essere zero. Una riga con più errori conta una volta. I conteggi per campo aiutano a individuare la causa. |
| `superficie_senza_intero` | Casi recuperabili con virgola seguita da una o due cifre, inclusi gli zeri. Il conteggio è separato da `superficie_zero`. |

Per NCF e superficie si applicano le [regole P0.09](../README.md#p009--ncf-superficie-e-date-di-occupazione). Numeri vuoti o pari a zero diventano `NULL`. NCF positivo deve essere intero. La superficie ammette il punto per gruppi di tre cifre e la virgola con una o due cifre decimali. **Solo per la superficie storica**, `,5` e `,50` valgono `0,50` perché il parser precedente eliminava gli zeri iniziali. `,0` e `,00` diventano `NULL`. `,501` blocca la conversione. Per i nuovi CSV rimane obbligatoria la parte intera.

La migrazione P0.09-bis richiede il formato esatto `gg/MM/aaaa` per le date testuali già archiviate. Il formato `gg-MM-aaaa` introdotto da P1.01-bis riguarda solo i [CSV in ingresso](../README.md#p009--ncf-superficie-e-date-di-occupazione). L'inizio è obbligatorio. La fine può essere assente, coincidente o successiva. Non sono previste date sostitutive, correzioni automatiche di dati incompatibili o esclusioni di righe. In caso di anomalie, confrontare con la fonte in ambiente autorizzato e ripetere la diagnosi dopo la verifica.

#### Conversione e ripristino

1. Verificare che `righe > 0`, `righe_incompatibili = 0` e `riscontro_registro = coincidente`. Verificare le dipendenze personalizzate. Lo script blocca la scrittura in presenza di trigger DML attivi su `UTENTI`.
2. Con un account DBA autorizzato, in una copia dello script cambiare solo la dichiarazione in `DECLARE @applica bit = 1;`. Eseguire il batch completo. Mantenere invariati i privilegi del servizio ETL.
3. Lo script ripete i controlli sotto blocco esclusivo, aggiorna i quattro valori per ID, applica tipi, vincoli e descrizioni e confronta le righe con i valori attesi prima del commit. Se fallisce, annulla la transazione. Non forzare l'aggiornamento svuotando le tabelle o alterando il registro.
4. Verificare `applicata = 1`, i conteggi e le [query del §7.8](#78-aggiornamento-p009). Riavviare solo il binario compatibile con P0.09. Un lotto già registrato rimane acquisito. Il primo nuovo lotto segue la normale procedura di sostituzione dello snapshot.
5. Se manca la risposta durante il commit, verificare schema, vincoli e conteggi in una nuova sessione prima di ogni tentativo. Lo script rifiuta una seconda conversione. Per tornare allo schema testuale dopo il commit serve il backup precedente e il binario corrispondente. Valutare con il DBA eventuali caricamenti successivi prima del ripristino.

## 8. Verifica dell'installazione

Usare un account di controllo autorizzato per le query di ispezione. Per l’identità ETL seguire il [`7.7](#77-privilegi-di-esecuzione-p202).

### 8.1 Versione e livello di compatibilità

Verificare il nome del database, la versione principale (almeno 16) e il livello di compatibilità (almeno 160).

```sql
SELECT
    SERVERPROPERTY('ProductVersion') AS versione_sql_server,
    SERVERPROPERTY('ProductMajorVersion') AS versione_principale,
    DB_NAME() AS database_corrente,
    compatibility_level AS livello_compatibilita
FROM sys.databases
WHERE database_id = DB_ID();
```

### 8.2 Schema

Dopo la creazione è attesa una riga con proprietario `dbo`.

```sql
SELECT s.name AS nome_schema, USER_NAME(s.principal_id) AS proprietario
FROM sys.schemas AS s
WHERE s.name = N'tari_utenti_sepi';
```

### 8.3 Tabelle

Verificare la presenza di `UTENTI`, `UTENTI_AGGIORNAMENTI` e `UTENTI_ESECUZIONI`.

```sql
SELECT s.name AS nome_schema, t.name AS nome_tabella, t.create_date AS data_creazione
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON t.schema_id = s.schema_id
WHERE s.name = N'tari_utenti_sepi'
ORDER BY t.name;
```

### 8.4 Indici

Sono attesi due indici per le chiavi primarie e un indice non univoco sul codice fiscale.

```sql
SELECT
    t.name AS nome_tabella,
    i.name AS nome_indice,
    i.type_desc AS tipo_indice,
    i.is_primary_key AS chiave_primaria,
    i.is_unique AS univoco
FROM sys.indexes AS i
INNER JOIN sys.tables AS t ON i.object_id = t.object_id
INNER JOIN sys.schemas AS s ON t.schema_id = s.schema_id
WHERE s.name = N'tari_utenti_sepi'
    AND i.index_id > 0
ORDER BY t.name, i.index_id;
```

### 8.5 Collation delle colonne testuali

Verificare che siano presenti 33 colonne testuali (26 in `UTENTI`, una in `UTENTI_AGGIORNAMENTI` e sei in `UTENTI_ESECUZIONI`) e che tutte abbiano collation `Latin1_General_100_CI_AS_SC`. La query è di sola lettura.

```sql
SELECT
    t.name AS nome_tabella,
    c.name AS nome_colonna,
    c.collation_name AS collation,
    CASE WHEN c.collation_name = N'Latin1_General_100_CI_AS_SC' THEN 1 ELSE 0 END AS conforme
FROM sys.columns AS c
INNER JOIN sys.tables AS t ON c.object_id = t.object_id
INNER JOIN sys.schemas AS s ON t.schema_id = s.schema_id
WHERE s.name = N'tari_utenti_sepi'
    AND t.name IN (N'UTENTI', N'UTENTI_AGGIORNAMENTI', N'UTENTI_ESECUZIONI')
    AND c.collation_name IS NOT NULL
ORDER BY t.name, c.column_id;
```

Sono attese 27 righe con `conforme = 1`.

## 9. Documentazione dei metadati

Lo schema e le colonne delle tabelle sono documentati tramite la proprietà estesa `MS_Description`. Le descrizioni sono consultabili in SQL Server Management Studio (SSMS) o dalle viste di catalogo. La query seguente estrae il dizionario dei dati e include anche eventuali colonne prive di descrizione.

```sql
SELECT
    s.name AS nome_schema,
    t.name AS nome_tabella,
    c.column_id AS posizione,
    c.name AS nome_colonna,
    ty.name AS tipo_dato,
    c.is_nullable AS ammette_null,
    CAST(ep.value AS nvarchar(4000)) AS descrizione
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON t.schema_id = s.schema_id
INNER JOIN sys.columns AS c ON t.object_id = c.object_id
INNER JOIN sys.types AS ty ON c.user_type_id = ty.user_type_id
LEFT JOIN sys.extended_properties AS ep
    ON ep.class = 1
    AND ep.major_id = c.object_id
    AND ep.minor_id = c.column_id
    AND ep.name = N'MS_Description'
WHERE s.name = N'tari_utenti_sepi'
ORDER BY t.name, c.column_id;
```

## 10. Sicurezza e protezione dei dati personali

Il database contiene dati personali e identificativi fiscali dei contribuenti. Il trattamento deve rispettare il Regolamento (UE) 2016/679 (GDPR), la normativa applicabile e le disposizioni organizzative dell'Ente.

- Applicare il principio del privilegio minimo e limitare l'accesso ai soggetti autorizzati.
- Separare le autorizzazioni di installazione da quelle di esecuzione del processo ETL.
- Utilizzare dati sintetici o adeguatamente anonimizzati in sviluppo e collaudo.
- Proteggere le copie di sicurezza e i file di interscambio.
- Evitare di registrare dati personali nei log salvo necessità documentate.
- Tenere credenziali, stringhe di connessione riservate e flussi di dati reali fuori dal repository.

## 11. Manutenzione ed evoluzione

Gestire le modifiche successive mediante script di migrazione versionati per rendere gli aggiornamenti tracciabili e riproducibili, preservare i dati e mantenere allineati database e applicativo negli ambienti di sviluppo, collaudo e produzione.

Aggiornare le proprietà estese e la documentazione tecnica insieme alla struttura delle tabelle.

## 12. Licenza

Gli script SQL fanno parte del progetto **ETL.TariUtentiSepi** e sono distribuiti secondo i termini della GNU Affero General Public License, versione 3 o successiva (AGPL-3.0-or-later). Consultare il file [LICENSE](../LICENSE) nella radice del repository.

Copyright © 2026 Comune di Pisa.
