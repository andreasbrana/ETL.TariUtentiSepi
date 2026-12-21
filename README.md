# ETL TARI Utenti SEPi

![Language](https://img.shields.io/badge/Language-C%23-green)
![Framework](https://img.shields.io/badge/Framework-.NET%20Framework%204.8-purple)
![Platform](https://img.shields.io/badge/Platform-Windows-blue)
![Database](https://img.shields.io/badge/Database-SQL%20Server%202022-red)
[![License](https://img.shields.io/badge/License-AGPL--3.0--or--later-blue)](LICENSE)
![Status](https://img.shields.io/badge/Status-Development-orange)
[![Build Status](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/workflows/build-net48.yml/badge.svg?branch=main)](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/workflows/build-net48.yml)

ETL process to acquire, process, and update TARI (waste tax) user records from SEPi’s (Pisa's revenue company) management system into the Municipality of Pisa’s Environmental Information System (SIA).

<!-- Procedura ETL (*Extract, Transform, Load*) per acquisire, elaborare e aggiornare nel Sistema Informativo Ambientale del Comune di Pisa l'anagrafe degli utenti della Tassa sui Rifiuti (TARI) proveniente dal gestionale di SEPi S.p.A. (Società Entrate Pisa). -->

> [!IMPORTANT]
> The project is in alpha. The executable can replace the TARI snapshot and register a batch in SQL Server. Use an isolated database and synthetic data for testing. See the [development status](#17-development-status) and the [project roadmap](ROADMAP.md).

## Indice

1. [Introduzione](#1-introduction)
2. [Finalità e obiettivi](#2-purpose-and-objectives)
3. [Contesto applicativo](#3-application-context)
4. [Architettura della soluzione](#4-architettura-della-soluzione)
5. [Origine e contenuto dei dati](#5-origine-e-contenuto-dei-dati)
6. [Processo ETL](#6-processo-etl)
7. [Modello dei dati](#7-modello-dei-dati)
8. [Tecnologie utilizzate](#8-tecnologie-utilizzate)
9. [Struttura del repository](#9-struttura-del-repository)
10. [Requisiti di sistema](#10-requisiti-di-sistema)
11. [Installazione](#11-installazione)
12. [Configurazione](#12-configurazione)
13. [Running the ETL process](#13-running-the-etl-process)
14. [Error handling and data integrity](#14-error-handling-and-data-integrity)
15. [Tracking updates](#15-tracking-updates)
16. [Security and personal data protection](#16-security-and-personal-data-protection)
17. [Development status](#17-development-status)
18. [Technical documentation](#18-technical-documentation)
19. [Author and ownership](#19-author-and-ownership)
20. [License](#20-license)

## 1. Introduction

The SIA requires an up-to-date, structured dataset on TARI accounts to manage, monitor, and plan municipal sanitation services.

**ETL.TariUtentiSepi** connects the tax information system to municipal applications dedicated to environmental management and integrated waste management. SEPi retains responsibility for managing tax information in the source system. The SIA acquires a copy of this information for institutional purposes within its remit.

## 2. Purpose and Objectives

- Automate the periodic acquisition of TARI user records and reduce manual operations.
- Ensure consistent and repeatable imports.
- Preserve the original representation of information from the source system.
- Ensure data integrity and consistency during updates.
- Track incoming data flows and make up-to-date data available to SIA applications.
- Promote interoperability with the Municipality’s other databases.
- Support the analysis, monitoring, and planning of environmental services.

## 3. Application Context

Within the scope of institutional purposes and applicable authorizations, information on TARI accounts can support the following activities:

- Identification of domestic and non-domestic accounts.
- Association of taxpayers with property units.
- Analysis of the geographical distribution of accounts.
- Management of information associated with waste disposal access cards.
- Integration with waste disposal records and geographical, cadastral, and toponymic databases.
- Calculation of statistical and geographical indicators to support the planning of waste collection services.

The ETL process handles data integration. The SIA application components handle data retrieval and subsequent processing.

## 4. Architettura della soluzione

La [separazione delle fasi ETL](Documentazione/P2.02/README.md) attua le [decisioni di P2.01](Documentazione/P2.01/README.md#decisioni-approvate) in un unico progetto .NET Framework 4.8. L’identità del processo ha il solo privilegio `EXECUTE` sullo schema applicativo.

### 4.1 Architettura logica

Il diagramma rappresenta il flusso previsto dal gestionale SEPi al SIA.

```mermaid
flowchart TD
    A["SEPi S.p.A.<br/>Gestionale TARI"] --> B["File di interscambio CSV"]
    B --> C["ETL.TariUtentiSepi<br/>Applicazione console C#"]
    C --> D["Acquisizione e validazione"]
    D --> E["Elaborazione dei dati"]
    E --> F["PubblicatoreSql<br/>Transazione unica"]
    F --> P["Procedure SQL<br/>EXECUTE sullo schema"]
    P --> S[("Staging locale in tempdb")]
    S --> V["Verifica e ricontrollo della consegna"]
    V --> G[("UTENTI")]
    P --> H[("UTENTI_AGGIORNAMENTI")]
    G --> I["Sistema Informativo Ambientale<br/>Comune di Pisa"]
    H --> I
    C --> R["RegistroEsecuzioni<br/>Procedura su sessioni dedicate"]
    R --> T[("UTENTI_ESECUZIONI")]
    R -.-> A1["Esito locale da recuperare in caso di guasto"]
    C -.-> L["Registrazione eventi e anomalie"]
    D -.-> L
    E -.-> L
    F -.-> L
```

### 4.2 Componenti

| Componente | Descrizione |
|---|---|
| Sistema sorgente | Gestionale TARI di SEPi S.p.A. |
| Flusso di interscambio | File CSV contenente i dati delle utenze TARI |
| Motore ETL | Applicazione console `ETL.TariUtentiSepi` |
| Sistema di destinazione | Microsoft SQL Server |
| Schema applicativo | `tari_utenti_sepi` |
| Sistema utilizzatore | Sistema Informativo Ambientale del Comune di Pisa |

### 4.3 Responsabilità applicative

`ImportaUltimoLotto` coordina il tentativo e il controllo iniziale dei duplicati. `SorgenteSepi` gestisce file e manifest. `TrasformatoreSepi` valida tutte le righe in memoria. `PubblicatoreSql` accetta un `LottoValidato` e governa l’intera transazione. La verifica di un commit incerto usa una nuova sessione in sola lettura.

Il [registro delle esecuzioni](Documentazione/P2.04/README.md) distingue i tentativi dai lotti pubblicati. Il servizio usa `RegistraEsecuzione` fuori dalla transazione di pubblicazione. Un duplicato genera una registrazione tecnica e lascia intatte le due tabelle dei dati.

Il flusso è unidirezionale, da SEPi verso il SIA. La procedura non prevede operazioni di scrittura sul gestionale SEPi.

## 5. Origine e contenuto dei dati

### 5.1 Sistema sorgente

SEPi S.p.A. fornisce i dati delle utenze TARI del Comune di Pisa tramite un flusso di interscambio in formato CSV (*Comma-Separated Values*). La struttura del file deve rispettare le specifiche concordate con il fornitore.

### 5.2 Contenuto informativo

| Categoria | Contenuto informativo |
|---|---|
| Identificazione del soggetto | Codice del contribuente nel gestionale SEPi |
| Dati anagrafici | Cognome, nome o denominazione |
| Identificativi fiscali | Codice fiscale e partita IVA |
| Residenza | Indirizzo, comune, CAP e provincia |
| Unità immobiliare | Identificativo dell'unità immobiliare |
| Toponomastica | Codice e specie della via, denominazione, numero civico, esponente e CAP |
| Classificazione dell'utenza | Domestica o non domestica |
| Occupazione | Date di inizio e fine occupazione |
| Tessere | Identificativi delle tessere per il conferimento dei rifiuti |
| Classificazione tariffaria | Categoria, sottocategoria e descrizione |
| Identificativi catastali | Foglio, particella e subalterno |
| Nucleo familiare | Numero dei componenti e fonte di aggiornamento |
| Superficie | Superficie imponibile ai fini TARI |

### 5.3 Conservazione dei dati sorgente

In `UTENTI` la data iniziale di occupazione è obbligatoria. La data finale può mancare oppure coincidere con l'inizio o seguirlo. Entrambe sono di tipo `date`. Il numero dei componenti familiari (`smallint`) e la superficie in metri quadrati (`decimal(10,2)`) ammettono solo valori positivi o `NULL`. Per questi quattro campi viene memorizzato il valore tipizzato. La grafia originale del CSV non è ricostruibile dalla tabella. I [vincoli SQL](Database/README.md#41-utenti) proteggono anche le scritture dirette.

### 5.4 Caratteristiche del tracciato

**P1.03 – Stato delle specifiche.** La consegna operativa attuale comprende il solo file delimitato. Nei materiali disponibili manca una specifica formale del produttore. Le osservazioni sul campione descrivono i flussi ricevuti. Le regole di accettazione sono decisioni dell’ETL.

| Aspetto | Osservato sui flussi ricevuti | Da confermare con SEPi |
|---|---|---|
| Consegna | File di testo `.txt` senza manifest | Nome definitivo, identificativo del lotto, periodicità, fine trasferimento e procedura di rettifica |
| Struttura | 30 colonne, separatore `;` anche a fine riga, terminatori LF | Nomi, ordine, eventuali evoluzioni del tracciato e preavviso delle modifiche |
| Codifica | Assenza di BOM, byte compatibili con Windows-1252, inclusi apostrofi tipografici | Codifica dichiarata e comunicazione di ogni cambio prima della consegna |
| Testi | Virgolette anche isolate, tabulazioni, spazi non separabili e punteggiatura | Virgolette letterali, esclusione dei separatori e dei ritorni a capo interni ai campi |
| Date | Date valorizzate in `gg-MM-aaaa` | Formati di date, numeri e valori assenti del [§6.2](#62-transform--elaborazione-e-validazione) |

L’intestazione di riferimento è riprodotta nelle [prove sintetiche](Tests/FlussoSintetico.cs). Il delimitatore terminale non costituisce una colonna.

```text
Codice soggetto;Cognome/Denominazione;Nome;Codice Fiscale;Partita IVA;Indirizzo residenza;Comune residenza;CAP residenza;Provincia residenza;U.I.;Specie;Denominazione via;Civico;Bis;CAP U.I.;Domestica/Non domestica;Data inizio occupazione;Data fine occupazione;Codice tessera;Tessera piattaforma;Codice via;Categoria;SubCategoria;Descrizione categoria;Foglio;Numero;Subalterno;NCF;Fonte aggiornamento NCF;Superficie;
```

Per l’esercizio consultare la [matrice dei controlli](#p103--controlli-sulla-consegna). Il formato del manifest descritto al §12.3 resta una proposta da concordare con il produttore.

## 6. Processo ETL

| Fase | Denominazione | Finalità |
|---|---|---|
| E | Extract | Acquisizione del flusso sorgente |
| T | Transform | Interpretazione, validazione ed elaborazione dei dati |
| L | Load | Caricamento nel sistema di destinazione |

### 6.1 Extract – Acquisizione

1. Individuare il file e verificarne l'esistenza e l'accessibilità.
2. Identificare il lotto e verificare se è già stato acquisito.
3. Per un lotto nuovo, controllare la consegna secondo il [§12.3](#123-consegna-del-csv-p008). Aprire il CSV in lettura condivisa, escludendo scritture e sostituzioni su Windows.
4. Verificare codifica, intestazione e struttura del tracciato.
5. Leggere progressivamente i record e completare i riscontri sullo stesso flusso prima di aprire la transazione di caricamento.

Se il flusso non soddisfa i requisiti di acquisizione, interrompere l'elaborazione e registrare l'anomalia.

### 6.2 Transform – Elaborazione e validazione

- Interpretare il CSV e associare i campi sorgente alle colonne di destinazione.
- Controllare il numero di campi di ciascun record e la lunghezza massima dei valori.
- Gestire i campi vuoti e i valori nulli secondo le specifiche del tracciato.
- Verificare la compatibilità con i tipi di destinazione e applicare le conversioni necessarie.
- Rilevare le anomalie e determinare la cardinalità del flusso.

Il parser rifiuta i valori troppo lunghi senza troncarli. Gli zeri iniziali del codice soggetto rimangono invariati. Per gli identificativi catastali si applicano le regole specifiche di P0.09 descritte di seguito.

#### Protezioni obbligatorie del CSV (P0.03)

Il flusso SEPi è uno snapshot completo. Prima di aprire la transazione di caricamento, l'applicazione deve completare la lettura del CSV e superare tutte le verifiche seguenti:

- **Da P1.03 sono obbligatorie esattamente le 30 colonne del [tracciato](#54-caratteristiche-del-tracciato).** Colonne aggiuntive, mancanti, duplicate o senza nome bloccano l’intero lotto. L’ordine può cambiare. Il confronto dei nomi ignora spazi esterni e differenze fra maiuscole e minuscole.
- Ogni record deve avere lo stesso numero di campi dell’intestazione. Per una colonna aggiuntiva la diagnosi riporta i conteggi atteso e ricevuto senza esporre nomi o valori imprevisti.
- Rifiuto dei record privi di dati utili nelle colonne effettivamente importate, anche quando il file contiene altri record validi. Le righe fisicamente vuote o costituite esclusivamente da spazi vengono ignorate.
- Verifica delle lunghezze dei valori normalizzati rispetto alle colonne `nvarchar(n)` del DDL (unità UTF-16); i valori non vengono troncati e il messaggio di errore non riporta i dati personali.
- Presenza di almeno un record acquisibile. In caso di errore, l'insieme dei dati parzialmente letti viene scartato e non è consentito chiamare la procedura di sovrascrittura.

Prima della transazione e della scrittura dei batch l’ETL controlla che esistano dati validati integralmente.

#### Adeguamento al tracciato SEPi (P0.03-bis)

L'analisi di uno snapshot SEPi del 16 dicembre 2026 ha evidenziato 30 campi informativi, un separatore `;` terminale nell'intestazione e in ogni record, righe LF, assenza di BOM, byte compatibili con Windows-1252 e virgolette doppie presenti come caratteri letterali. La formalizzazione di tali caratteristiche da parte di SEPi resta necessaria.

- La codifica è dichiarata obbligatoriamente nel file INI: `windows-1252` o `utf-8`. Non viene rilevata automaticamente. La decodifica non sostituisce sequenze non valide con caratteri di rimpiazzo.
- Un BOM UTF-8 è ammesso solo con `utf-8`; i BOM UTF-16/UTF-32 e il BOM UTF-8 con `windows-1252` bloccano l'acquisizione. In assenza di BOM non è sempre possibile distinguere le due codifiche dai soli byte: il parametro deve corrispondere al flusso effettivamente fornito.
- Con `separatore_terminale_csv=true`, il separatore finale è obbligatorio per l'intestazione e ogni record non vuoto. Viene rimosso esattamente un carattere prima della suddivisione in campi, preservando anche un eventuale ultimo campo informativo vuoto. Con `false` non avviene alcuna rimozione.
- Le virgolette doppie sono caratteri letterali, anche a inizio campo e se non bilanciate. Non sono qualificatori testuali e non sono eliminate o interpretate come escape. Le righe di sole virgolette, spazi e separatori non costituiscono record utili.
- Viene letto un record per riga fisica (LF o CRLF). Non sono supportati valori contenenti il separatore, campi qualificati secondo RFC 4180 o record multilinea; una struttura con numero di campi non conforme viene rifiutata. Non si presuppone che un flusso con tali caratteristiche possa essere interpretato correttamente.

Restano invariati i controlli di P0.03, compresi il rifiuto delle intestazioni non valide e dei flussi senza record, la verifica delle lunghezze e l'invalidazione dei dati parziali in caso di errore.

#### P0.09 – NCF, superficie e date di occupazione

Il parser valida l'intero lotto prima della transazione e produce valori di tipo `Int16`, `Decimal` e `DateTime`. Il pubblicatore invia i dati con un parametro JSON Unicode. I numeri usano il punto decimale e le date il formato `yyyy-MM-dd` solo nel trasferimento interno verso SQL. Il formato del CSV resta invariato.

| Campo CSV | Regola | Esempio |
|---|---|---|
| Data inizio occupazione | Data di calendario obbligatoria nel formato esatto `gg-MM-aaaa` | `29-02-2024` |
| Data fine occupazione | Stesso formato, uguale o successiva all'inizio. Campo vuoto ammesso | `01-03-2024` |
| NCF | Intero fino a 32 767 | `0003` → `3` |
| Superficie | Fino a otto cifre intere e due decimali, con virgola decimale | `1.234,56` → `1234.56` |

**[P1.01-bis](ROADMAP.md#p101-bis--formato-delle-date-di-occupazione).** Nei CSV SEPi le date valorizzate richiedono due cifre per giorno e mese, quattro per l'anno e il trattino come separatore. Barre, separatori misti e spazi esterni bloccano l'intero lotto con codice `1` prima di qualsiasi scrittura. Il formato della data del lotto (`yyyyMMdd`) e il tipo SQL `date` restano invariati. La [migrazione P0.09-bis](Database/README.md#79-aggiornamento-p009-bis) continua a leggere le date testuali già archiviate in formato `gg/MM/aaaa`.

Nei campi numerici gli spazi esterni vengono rimossi. Il punto facoltativo separa gruppi di tre cifre. I campi vuoti e gli zeri, inclusi `0000` e `0,00`, diventano `NULL` per entrambi i numeri. La superficie `0,50` vale mezzo metro quadrato. Una data finale vuota diventa `NULL`.

Date impossibili o invertite, valori negativi o fuori intervallo, numeri con raggruppamenti irregolari, più di due decimali, NCF positivo con virgola e la stringa letterale `NULL` nei quattro campi bloccano l'intero lotto con codice `1`. Il log identifica la riga e il campo senza riportare il valore.

#### P0.09 – Identificativi catastali

Foglio, Numero (particella) e Subalterno sono identificativi testuali facoltativi. Per ciascuno dei tre campi il parser applica le stesse operazioni, nell'ordine indicato.

1. Elimina gli spazi esterni con `Trim()` e conserva quelli interni.
2. Rimuove tutti gli zeri iniziali, anche in presenza di lettere o barre.
3. Rimuove il suffisso finale `,00` anche dai valori alfanumerici.
4. Se il risultato è vuoto, memorizza `NULL`. Vale anche per i campi vuoti, di soli spazi o di soli zeri.
5. Verifica il limite di `nvarchar(8)` sul testo risultante. Se supera otto unità UTF-16, rifiuta l'intero lotto prima della scrittura.

| Valore CSV | Valore in `UTENTI` |
|---|---|
| `0007` | `7` |
| `0012A,00` | `12A` |
| `0045/2,00` | `45/2` |
| `00AB123456,00` | `AB123456` |
| `0000,00` | `NULL` |

La normalizzazione è irreversibile. Per esempio, `0007` e `7` producono lo stesso identificativo in tabella.

#### P0.09 – Fonte aggiornamento NCF

La colonna CSV `Fonte aggiornamento NCF` indica la provenienza del dato. L'ETL la registra in `fonte_aggiornamento_ncf` come testo facoltativo indipendente dal numero di componenti familiari. Un NCF valorizzato ammette una fonte assente. Una fonte valorizzata viene acquisita anche se NCF è `NULL`.

Il parser rimuove gli spazi esterni con `Trim()`, tutti gli zeri iniziali e il suffisso finale `,00`, anche per codici alfanumerici e descrizioni. Conserva gli spazi interni. Se il risultato è vuoto, memorizza `NULL`. Il limite di `nvarchar(32)` si applica al risultato. Oltre 32 unità UTF-16 l'intero lotto viene rifiutato prima della scrittura, senza troncamenti.

| NCF nel CSV | Fonte nel CSV | NCF in SQL | Fonte in SQL |
|---|---|---|---|
| `3` | Campo vuoto o soli spazi | `3` | `NULL` |
| `3` | `0000,00` | `3` | `NULL` |
| `0` | `00DA ANAGRAFE,00` | `NULL` | `DA ANAGRAFE` |
| Campo vuoto | `0012A` | `NULL` | `12A` |

#### Controllo opzionale della riduzione di cardinalità

Se presente il parametro INI `riduzione_massima_cardinalita_percentuale` (vedi sezione 12), prima della cancellazione la transazione legge l'ultima cardinalità registrata in `UTENTI_AGGIORNAMENTI`, ordinando per `data_ora DESC, aggiornamento DESC`, e blocca lo snapshot quando la riduzione supera la soglia.

- Una riduzione identica alla soglia e un aumento di cardinalità sono ammessi.
- Il primo caricamento, senza storico, è ammesso solo se `UTENTI` è vuota; in assenza di una base storica valida con dati già presenti si interrompe l'aggiornamento.
- Una cardinalità storica nulla, zero o non positiva interrompe il caricamento quando il controllo è attivo.
- In caso di errore nella verifica SQL, la transazione viene annullata senza cancellare i dati.
- Se il parametro è assente o vuoto, il confronto percentuale è disabilitato; tutti i controlli strutturali del CSV e la protezione dai flussi senza record restano attivi.

La soglia riguarda la variazione rispetto allo storico. La verifica del numero di righe effettivamente pubblicate è sempre obbligatoria.

### 6.3 Load – Caricamento

#### P0.05 – Gestione della concorrenza e riconciliazione post-caricamento

La prima consultazione del registro evita di leggere un CSV già acquisito. Durante la lettura un altro processo può completare un aggiornamento. Per questo la decisione di sostituire lo snapshot avviene **dentro la transazione**, dopo la validazione completa del CSV.

1. Acquisire con `sys.sp_getapplock` un blocco esclusivo sulla risorsa `ETL.TariUtentiSepi:UTENTI:<object_id>`. Il blocco è comune a tutti i lotti della stessa tabella nel database, anche se le esecuzioni partono da host diversi. SQL Server lo rilascia al commit o al rollback.
2. Rileggere il registro con `UPDLOCK, HOLDLOCK`. Se il lotto è stato acquisito nel frattempo, chiudere la transazione senza modifiche e registrare il duplicato nel registro tecnico. Se il lotto è inedito ma esiste una data `yyyyMMdd` successiva, interrompere con codice `1` per preservare lo snapshot più recente.
3. Verificare lo schema del registro e i tipi e la nullabilità dei quattro campi di P0.09. Applicare l’eventuale soglia di riduzione e caricare lo [staging locale](Documentazione/P2.03/README.md) con `CaricaStaging`. Verificare su SQL che il conteggio e i progressivi corrispondano al lotto validato e che le righe appartengano al tentativo e alla transazione correnti.
4. Ricontrollare la consegna in `solo_csv` senza manifest. Solo dopo questi riscontri `PreparaCaricamento` cancella lo snapshot con blocco esclusivo sulla tabella. `InserisciUtenze` trasferisce le righe dalla temporanea in gruppi di massimo 10.000 ordinati per progressivo.
5. Confrontare `COUNT_BIG(*)` su `UTENTI` con il numero di record validati. Inserire nel registro il conteggio verificato. Rileggere la registrazione del lotto, che deve essere unica e avere la stessa cardinalità, e ricontare `UTENTI` per rilevare anche modifiche causate dalla registrazione.
6. Eseguire il commit solo dopo tutti i riscontri. Il log riporta `righe riconciliate` per le nuove acquisizioni. Una discordanza comporta rollback e codice `1`.

L'attesa per il blocco applicativo è di **10 secondi**. Alla scadenza la procedura termina con codice `1`. Prima di riprovare, verificare l'esito dell'altra esecuzione. Il limite riguarda solo l'acquisizione del blocco. Le letture ordinarie di `UTENTI` possono attendere durante la sostituzione. La riconciliazione controlla i conteggi e la registrazione del lotto. Non confronta ogni singolo valore del CSV con le colonne SQL.

#### P0.05-bis – Gestione dell'incertezza dell'esito del commit

Da P0.07 ogni avvio di importazione riceve un GUID prima della lettura della configurazione. Il tentativo di pubblicazione usa lo stesso GUID come `id_esecuzione` (§15.4). L'ETL lo registra e lo verifica insieme al lotto e alla cardinalità nella stessa transazione. Due processi possono avere la stessa data e lo stesso numero di righe, ma identificativi diversi.

In caso di errore durante la conferma della scrittura, l'ETL rilascia la transazione originale e tenta una sola riconnessione su una nuova sessione SQL. Riacquisisce il blocco di P0.05, legge il registro e conta le righe di `UTENTI` in una transazione di sola lettura. Confronta il tentativo con la sua registrazione e le righe correnti con il lotto di data più recente. Questo evita di attribuire al tentativo uno snapshot pubblicato nel frattempo da un altro processo.

**La perdita della risposta al commit restituisce sempre il codice `1`**. Cercare nel log `FALLIMENTO PROCEDURA`, il lotto e `esecuzione=`. L'ETL non ripete automaticamente la scrittura.

| Esito nel log | Azione |
|---|---|
| Commit confermato dopo la riconnessione | Il tentativo è registrato e i conteggi sono coerenti. Non ripetere il lotto, anche se nel frattempo è stato superato. |
| Lotto assente, ripetizione consentita | La verifica non ha trovato il lotto e lo stato delle tabelle è coerente. Si può rilanciare la normale procedura sullo stesso file. |
| Lotto assente e superato | È già disponibile un lotto più recente. Non ripetere quello precedente. |
| Esito incerto | Sospendere i tentativi sul lotto e verificare manualmente identificativo, cardinalità, ultimo lotto e contenuto di `UTENTI` (§15). La sola data del lotto non identifica chi lo ha pubblicato. |

Il tentativo di riconnessione prevede un timeout di 5 secondi, l'attesa del blocco di 10 secondi e il comando di verifica di 15 secondi. Errori di connessione, blocco o lettura producono un esito incerto. Gli errori prima dell'invio del commit seguono il percorso di rollback di P0.05.

#### P1.01 – Timeout di caricamento

La preparazione di `UTENTI` e la copia in due passaggi hanno [due limiti indipendenti](#124-timeout-sql-p101). L'ETL mantiene la stessa transazione per lo staging, la cancellazione, tutti i batch da 10.000 righe e il registro.

Se un limite scade prima del commit, l'ETL tenta il rollback della transazione aperta, rilascia la sessione e restituisce `1`. Con rollback riuscito, `caricate=0` e lo snapshot precedente rimane disponibile. Risolvere il blocco prima di rilanciare il lotto. Con `categoria=Rollback` e `caricate=incerto` verificare manualmente entrambe le tabelle. Se il commit è già stato inviato, seguire P0.05-bis anche quando scade il tempo di verifica. L'ETL non ripete il commit.

#### P1.02 – Recupero dopo un errore

Lo scheduler continua a ricevere `0` o `1`. **Il codice `1` da solo non autorizza un rilancio.** Conservare anche lo standard error dello scheduler. Cercare l’unico evento `FALLIMENTO PROCEDURA` per `esecuzione=` nel log o su standard error. Leggere il lotto, i conteggi e l’indicazione `recupero=` prima di intervenire.

| Indicazione | Quando compare | Azione dell’operatore |
|---|---|---|
| `Correggere` | Configurazione, consegna, validazione, permessi o altro errore senza pubblicazione | Correggere la causa. Prima di rilanciare, verificare quale CSV verrà selezionato. |
| `Riprovare` | Timeout di connessione, blocco, preparazione o copia senza pubblicazione, oppure verifica del commit con lotto assente e ripetibile | Attendere il ripristino del servizio o la rimozione del blocco. Riprovare se il lotto è ancora quello da acquisire. |
| `Verificare` | Rollback non confermato, verifica del commit interrotta o riscontri incoerenti. Il conteggio è `caricate=incerto` | Sospendere i rilanci. Confrontare lotto, GUID e cardinalità nel [registro](#15-tracking-updates) e controllare `UTENTI` rispetto all’ultimo snapshot. Se permane il dubbio, coinvolgere il DBA. |
| `NonRipetere` | Commit confermato, lotto già acquisito o superato | Evitare un nuovo caricamento. Risolvere l’eventuale errore di log o rilascio. Un commit confermato conserva il numero di righe pubblicate. |

L’ETL non esegue rilanci automatici. Se fallisce anche il rilascio, l’evento conserva la causa iniziale e aggiunge `secondario=RilascioDatabase` o l’altra operazione interessata. Con `categoria=Rollback`, `origine=` identifica il primo errore. Se la sessione SQL si interrompe durante la scrittura, il rollback resta da verificare anche quando il client termina la chiamata senza eccezioni. Con `categoria=Commit`, `secondario=VerificaCommit` segnala che il controllo non è riuscito. Se fallisce la scrittura della diagnosi, lo standard error riporta anche `secondario=Log`. Se il log è la prima causa, compare `categoria=Log`.

#### P1.04 – Ripresa dopo un’interruzione con due processi

Se una sessione SQL cade durante la copia, il processo in attesa può ancora pubblicare il lotto. Prima di rilanciare, attendere la fine di entrambe le esecuzioni e distinguere i due eventi finali tramite `esecuzione=`.

1. Con `recupero=Verificare` confrontare il GUID di ciascun processo con `id_esecuzione` nel [registro](#15-tracking-updates). Verificare che `UTENTI` corrisponda al lotto più recente pubblicato, anche per numero di righe.
2. Se il secondo processo ha pubblicato lo stesso lotto o uno più recente, evitare il rilancio. Un duplicato scrive solo nel registro tecnico e termina con `0` se la registrazione e il log riescono. Un lotto mai acquisito e ormai superato termina con `1` e `recupero=NonRipetere`.
3. Se il secondo processo ha esaurito i 10 secondi di attesa, il suo `recupero=Riprovare` riguarda solo quel processo. Confermare il rilascio del blocco, l’assenza di nuove registrazioni e l’integrità dello snapshot precedente. Solo dopo questi riscontri rilanciare una volta il lotto valido più recente e verificarne la pubblicazione. In caso di dubbi sospendere i rilanci e coinvolgere il DBA.

Le [prove di ripresa](Tests/P0.04-bis/README.md#p104--concorrenza-e-ripresa-dopo-uninterruzione) usano esclusivamente dati sintetici.

### 6.4 Diagramma di flusso obiettivo

```mermaid
flowchart TD
    A([Avvio]) --> B[Lettura configurazione]
    B --> B0{Database e apertura registro disponibili?}
    B0 -- No --> X0[Appoggio locale se disponibile]
    B0 -- Sì --> C{File disponibile?}
    C -- No --> X[Registrazione anomalia]
    C -- Sì --> D[Identificazione aggiornamento]
    D --> D0{Lotto annotato nel registro tecnico?}
    D0 -- No --> X0
    D0 -- Sì --> E{Lotto già acquisito?}
    E -- Sì --> F{Chiusura registro tecnico confermata?}
    E -- No --> G[Verifica consegna e lettura CSV]
    G --> H{Flusso e controlli di consegna validi?}
    H -- No --> X
    H -- Sì --> H0{Conteggi registrati su SQL?}
    H0 -- No --> X0
    H0 -- Sì --> I[Apertura transazione]
    I --> B1{Blocco esclusivo acquisito?}
    B1 -- No --> R
    B1 -- Sì --> B2{Nuova lettura del registro}
    B2 -- Già acquisito --> B3[Commit senza scritture]
    B3 --> F
    B2 -- Superato o errore --> R
    B2 -- Nuovo --> J{Controllo cardinalità preliminare superato?}
    J -- No --> R
    J -- Sì --> J1[Caricamento staging locale]
    J1 --> J2{Staging e consegna verificati?}
    J2 -- No --> R
    J2 -- Sì --> L[Preparazione e inserimenti in UTENTI]
    L --> M{Caricamento corretto?}
    M -- No --> R[Rollback]
    M -- Sì --> N[Conteggio righe in UTENTI]
    N --> O{Cardinalità coerente?}
    O -- No --> R
    O -- Sì --> P[Registrazione aggiornamento]
    P --> Q{Registro e conteggio finale coerenti?}
    Q -- No --> R
    Q -- Sì --> S[Commit]
    R --> X
    S --> S1{Conferma ricevuta?}
    S1 -- Sì --> F
    S1 -- No --> S2[Nuova sessione e verifica del tentativo]
    S2 --> X
    F -- Sì --> L1{Log conclusivo riuscito?}
    L1 -- Sì --> T([Uscita 0])
    L1 -- No --> X
    F -- No --> X0
    X --> X1{Errore registrato su SQL?}
    X1 -- No --> X0
    X1 -- Sì --> U([Uscita 1])
    X0 --> U
```

## 7. Modello dei dati

Lo schema SQL Server dedicato `tari_utenti_sepi` comprende tre tabelle.

### 7.1 UTENTI

`[tari_utenti_sepi].[UTENTI]` raccoglie le informazioni anagrafiche, fiscali, territoriali e tecniche delle utenze TARI.

| Caratteristica | Valore |
|---|---|
| Numero di colonne | 31 |
| Chiave primaria | `id` |
| Tipo di chiave | `int IDENTITY(1,1)` |
| Indice secondario | `ix_UTENTI_Codice_Fiscale` |
| Collation delle colonne testuali | `Latin1_General_100_CI_AS_SC` |

La chiave primaria identifica il record nel database di destinazione.

### 7.2 UTENTI_AGGIORNAMENTI

`[tari_utenti_sepi].[UTENTI_AGGIORNAMENTI]` è destinata allo storico delle acquisizioni.

| Campo | Descrizione |
|---|---|
| `aggiornamento` | Identificativo univoco del lotto |
| `cardinalita` | Numero di righe verificate in `UTENTI` al caricamento del lotto |
| `data_ora` | Data e ora di registrazione dell'aggiornamento |
| `id_esecuzione` | GUID del tentativo di pubblicazione, nullo per i lotti precedenti a P0.05-bis |

### 7.2.1 UTENTI_ESECUZIONI

`UTENTI_ESECUZIONI` registra ogni tentativo `-a` e `-a -p` con il GUID del log. Prima della pubblicazione una scrittura SQL non confermata blocca il lotto. Un guasto dopo il commit produce codice `1` e preserva l’indicazione `NonRipetere`. Una riga senza fine o un’evidenza `Incerta` richiedono un riscontro manuale.

Le [istruzioni operative](Documentazione/P2.04/README.md) descrivono i campi, la consultazione e il recupero dei file locali. Il DBA gestisce gli accessi e applica i tempi di conservazione dell’ente.

### 7.3 Regole di confronto dei dati testuali

Tutte le 33 colonne testuali utilizzano esplicitamente `Latin1_General_100_CI_AS_SC`, indipendentemente dalla collation predefinita del database.

| Proprietà | Significato |
|---|---|
| `CI` | Non distingue maiuscole e minuscole, anche nel codice fiscale e nella chiave `aggiornamento` |
| `AS` | Distingue lettere accentate e non accentate |
| `SC` | Supporta i caratteri Unicode supplementari nelle colonne `nvarchar` |

La collation disciplina i confronti fra stringhe. Le installazioni esistenti richiedono una migrazione dedicata e una verifica preventiva dell'univocità della chiave `aggiornamento`.

La [documentazione del database](Database/README.md) descrive strutture, indici, vincoli e modalità di installazione.

## 8. Tecnologie utilizzate

| Tecnologia | Impiego |
|---|---|
| C# 13 e Microsoft .NET Framework 4.8 | Sviluppo dell'applicazione console |
| Microsoft Windows | Piattaforma di esecuzione |
| Microsoft SQL Server e Transact-SQL | Gestione del database e definizione delle strutture dati |
| CSV | Interscambio dei dati |
| XML | Configurazione applicativa |
| Git e GitHub | Controllo di versione e gestione del repository |

## 9. Struttura del repository

```text
ETL.TariUtentiSepi/
├── Database/
│   ├── DDL/
│   │   ├── CreazioneSchema.sql
│   │   ├── CreazioneTabelle.sql
│   │   └── CreazioneStoredProcedure.sql
│   ├── Migrazioni/
│   │   ├── P0.05-bis.sql
│   │   ├── P0.09.sql
│   │   └── P0.09-bis.sql
│   └── README.md
├── Documentazione/
│   ├── P2.01/
│   ├── P2.02/
│   ├── P2.03/
│   └── P2.04/
├── ETL.TariUtentiSepi/
│   ├── Classi/
│   ├── Interfacce/
│   ├── Properties/
│   │   └── AssemblyInfo.cs
│   ├── app.config
│   ├── ETL.TariUtentiSepi.csproj
│   └── Program.cs
├── Strumenti/
│   ├── Crea-ManifestCsv.ps1
│   ├── Misura-VolumiCsv.ps1
│   ├── Proteggi-PasswordSql.ps1
│   └── Recupera-Esecuzione.ps1
├── ETL.TariUtentiSepi.slnx
├── .gitattributes
├── .gitignore
├── LICENSE
├── ROADMAP.md
└── README.md
```

| File o cartella | Descrizione |
|---|---|
| [Database](Database/) | Script SQL e documentazione del database |
| [Database/DDL](Database/DDL/) | Definizione degli oggetti del database |
| [Database/Migrazioni](Database/Migrazioni/) | Aggiornamenti del registro e degli schemi esistenti di `UTENTI` |
| [ETL.TariUtentiSepi](ETL.TariUtentiSepi/) | Codice sorgente dell'applicazione |
| [Program.cs](ETL.TariUtentiSepi/Program.cs) | Punto di ingresso dell'applicazione |
| [app.config](ETL.TariUtentiSepi/app.config) | Configurazione dell'applicazione |
| [ETL.TariUtentiSepi.csproj](ETL.TariUtentiSepi/ETL.TariUtentiSepi.csproj) | Definizione del progetto C# |
| [ETL.TariUtentiSepi.slnx](ETL.TariUtentiSepi.slnx) | Soluzione Visual Studio |
| [LICENSE](LICENSE) | Licenza di distribuzione |
| [README.md](README.md) | Documentazione generale |
| [Documentazione/P2.01](Documentazione/P2.01/README.md) | Analisi, progetto architetturale e transizione |
| [Documentazione/P2.02](Documentazione/P2.02/README.md) | Separazione delle fasi ETL e ruolo applicativo |
| [Documentazione/P2.03](Documentazione/P2.03/README.md) | Staging SQL, isolamento del tentativo e trasferimento alla destinazione |
| [Documentazione/P2.04](Documentazione/P2.04/README.md) | Registro SQL e recupero amministrativo degli esiti locali |
| [ROADMAP.md](ROADMAP.md) | Piano della Fase 3 e chiusura della Fase 2 |

## 10. Requisiti di sistema

### 10.1 Ambiente di sviluppo

- Microsoft Windows e Visual Studio 2022 v17.14 con supporto per C# 13 e soluzioni `.slnx`.
- .NET Framework 4.8 Developer Pack e MSBuild.
- Git per il controllo di versione.
- Microsoft SQL Server 2022 o successivo, con livello di compatibilità almeno pari a 160, e SQL Server Management Studio (SSMS) o equivalente per le attività sul database.

Il progetto imposta esplicitamente `<LangVersion>13.0</LangVersion>` senza modificare il framework di destinazione .NET Framework 4.8. Poiché C# 13 non è la versione del linguaggio ufficialmente supportata per .NET Framework 4.8, l'uso delle singole funzionalità è subordinato alla verifica della compatibilità con il framework, il runtime e le librerie di destinazione. Le dipendenze devono essere compatibili con `net48`.

### 10.2 Ambiente di esecuzione

| Componente | Requisito previsto |
|---|---|
| Sistema operativo | Microsoft Windows compatibile con il framework |
| Runtime | Microsoft .NET Framework 4.8 |
| Database | Microsoft SQL Server 2022 o successivo con livello di compatibilità almeno pari a 160 |
| Connettività | Accesso al database di destinazione |
| File system | Accesso alle cartelle di interscambio e di registrazione degli eventi |

SQL Server 2022 con livello di compatibilità 160 costituisce la baseline tecnologica di riferimento. Versioni successive del motore o livelli di compatibilità superiori richiedono la verifica della compatibilità funzionale e prestazionale dell'applicazione e l'approvazione del DBA.

## 11. Installazione

### 11.1 Acquisizione del codice sorgente

```bash
git clone https://github.com/andreasbrana/ETL.TariUtentiSepi.git
cd ETL.TariUtentiSepi
```

### 11.2 Predisposizione del database

Per la prima installazione, selezionare il database di destinazione in SSMS e seguire le [istruzioni di installazione e verifica](Database/README.md).

| Ordine | Script |
|---:|---|
| 1 | [CreazioneSchema.sql](Database/DDL/CreazioneSchema.sql) |
| 2 | [CreazioneTabelle.sql](Database/DDL/CreazioneTabelle.sql) |
| 3 | [CreazioneStoredProcedure.sql](Database/DDL/CreazioneStoredProcedure.sql) — crea `UTENTI_ESECUZIONI`, installa le 16 procedure e configura il ruolo ETL |

Per aggiornare le quattro colonne ancora testuali di `v1.1.0-alpha.4`, fermare l'ETL e scegliere **un solo percorso**. Entrambi conservano `UTENTI_AGGIORNAMENTI`.

| Stato di `UTENTI` | Procedura |
|---|---|
| Vuota | [P0.09](Database/README.md#78-aggiornamento-p009) aggiorna solo lo schema. |
| Popolata | [P0.09-bis](Database/README.md#79-aggiornamento-p009-bis) parte in sola diagnosi. La conversione esplicita conserva gli ID e le altre colonne. Una sola riga incompatibile blocca l'intera migrazione. |

Non svuotare la tabella per cambiare percorso. Un lotto già registrato non ripopola lo snapshot. Se le quattro colonne sono già tipizzate, verificare lo schema e usare il binario aggiornato.

Per le installazioni antecedenti a P0.05-bis applicare anche la [migrazione del registro](Database/Migrazioni/P0.05-bis.sql) se manca `id_esecuzione`. Per aggiornamenti da prima di P0.06 adeguare la sezione `[DATABASE]` dell’INI (§12).

> **[Aggiornamento a P2.04](Database/README.md#installazione-e-aggiornamento-a-p204) anche da P2.03.** A scheduler fermo il DBA esegue il terzo script e verifica i [privilegi effettivi](Database/README.md#77-privilegi-di-esecuzione-p202). Verificare il contratto `204`, predisporre `EsecuzioniDaRecuperare` su disco locale accanto all’eseguibile e distribuire insieme il nuovo eseguibile e le procedure. La tabella locale in `tempdb` viene creata dall’eseguibile. Il ruolo mantiene il solo `EXECUTE` sullo schema. L’INI di alpha.7 resta valido.

### 11.3 Compilazione

Aprire `ETL.TariUtentiSepi.slnx` in Visual Studio e selezionare `Debug` per sviluppo e collaudo oppure `Release` per la distribuzione.

In alternativa, dalla radice del repository nel Developer Command Prompt di Visual Studio, eseguire:

```powershell
msbuild ETL.TariUtentiSepi\ETL.TariUtentiSepi.csproj /t:Rebuild /p:Configuration=Release
```

#### Compilazione automatica e artefatti GitHub Actions

Il workflow [Build .NET Framework 4.8](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/workflows/build-net48.yml) compila il progetto in configurazione `Release` mediante MSBuild in un ambiente Windows Server 2022. Si attiva sui push e sulle pull request verso `main` e può essere avviato manualmente. Il badge Build Status mostra l'esito del workflow sul branch `main`.

Prima della pubblicazione il workflow esegue i [test del parser](Tests/P0.03/) e i [test di propagazione degli esiti](Tests/P0.04/) con dati sintetici. Se i test riescono, il workflow pubblica un archivio denominato `ETL.TariUtentiSepi-net48-Release-<run_number>-<run_attempt>`, conservato per 30 giorni. L'archivio contiene l'eseguibile, il file `ETL.TariUtentiSepi.exe.config`, le eventuali DLL e i file PDB di compilazione, lo script `Proteggi-PasswordSql.ps1`, la licenza e un riferimento al commit sorgente (`SOURCE.txt`). Non include il file INI operativo, i CSV di produzione o i log applicativi.

Per scaricare l'archivio, accedere a **Actions**, selezionare il workflow e la relativa esecuzione, quindi scegliere l'artefatto nella sezione **Artifacts**. È necessario essere autenticati su GitHub e disporre dell'accesso in lettura al repository.

La compilazione automatica non esegue il processo ETL e non accede al database. Gli artefatti sono risultati di compilazione destinati al collaudo, non versioni ufficiali approvate per la produzione.

#### P0.04-bis – Collaudo di integrazione automatizzato su SQL Server 2022

Il workflow dedicato [Integration Tests – SQL Server 2022](.github/workflows/integration-sql2022.yml) si avvia manualmente da **Actions → Integration Tests – SQL Server 2022 → Run workflow**. Compila l'ETL in Release, installa SQL Server 2022 Express su Windows e applica il DDL del repository a un database temporaneo con compatibilità 160.

Il [piano di collaudo](Tests/P0.04-bis/) comprende 12 scenari di base, 10 scenari P0.05, 9 scenari P0.05-bis, 8 scenari P0.06, 2 scenari P0.07, 15 scenari P0.08, 17 scenari P0.09, 13 scenari P0.09-bis, 15 scenari P1.01, 4 scenari P1.01-bis, 5 scenari P1.02, 21 scenari P1.03, 16 scenari P1.04, 14 scenari P1.05, 8 scenari P2.02, 16 scenari P2.03 e 17 scenari P2.04. Il workflow li esegue con `-a` e `-a -p`, per un totale di 404 prove. Usa dati sintetici per verificare codici di uscita, log, transazioni, esecuzioni concorrenti e riconciliazione.

### 11.4 Distribuzione

La compilazione Release genera i file in `ETL.TariUtentiSepi\bin\Release\`. Distribuire l'eseguibile insieme al file di configurazione e alle eventuali librerie richieste.

## 12. Configurazione

In fase di compilazione il file XML `app.config` viene copiato nella cartella di destinazione con il nome `ETL.TariUtentiSepi.exe.config`.

La configurazione operativa è letta da `Configurazione.cs` mediante un file INI denominato `ETL.TariUtentiSepi.ini`, collocato nella stessa cartella dell'eseguibile.

| Sezione | Parametri |
|---|---|
| `[LOG]` | `file` |
| `[AGGIORNAMENTI]` | `percorso`, `prefisso`, `suffisso`, `estensione`, `separatore_csv`, `codifica_csv`, `separatore_terminale_csv`, `riduzione_massima_cardinalita_percentuale` (opzionale), `modalita_consegna` e `stabilita_csv_secondi` (§12.3) |
| `[DATABASE]` | `server`, `nome`, `schema`, `autenticazione`. Solo per SQL occorrono anche `utente` e `file_password`. I due timeout sono opzionali (§12.4). |

### 12.1 Credenziali e cifratura SQL Server (P0.06)

Scegliere una sola delle due configurazioni. Rimuovere la voce `password` dagli INI precedenti e ruotare il segreto se è stato esposto. Una sezione duplicata, una chiave sconosciuta, una password in chiaro o una combinazione ambigua bloccano l'avvio con codice `1`. Non avviene alcun passaggio automatico da un metodo all'altro.

**Autenticazione Windows consigliata**. Assegnare al ruolo `etl_tari_caricamento` l'utente di database associato all'identità Windows che esegue il processo. Per i lanci pianificati conta l'account dell'attività, che può essere diverso da quello dell'operatore.

```ini
[DATABASE]
server=sql.example.org
nome=Ambiente
schema=tari_utenti_sepi
autenticazione=windows
```

**Autenticazione SQL con DPAPI**. Se serve un login SQL, aprire PowerShell sul computer dell'ETL con l'account Windows che lo eseguirà e con il relativo profilo caricato. Predisporre una cartella locale ad accesso limitato. Lo [script](Strumenti/Proteggi-PasswordSql.ps1) richiede la password in modo interattivo e genera un nuovo file cifrato senza sovrascrivere quello esistente.

```powershell
.\Strumenti\Proteggi-PasswordSql.ps1 -Percorso 'C:\ETL\Segreti\sepi.dpapi'
```

```ini
[DATABASE]
server=sql.example.org
nome=Ambiente
schema=tari_utenti_sepi
autenticazione=sql
utente=etl_sepi
file_password=C:\ETL\Segreti\sepi.dpapi
```

Un percorso relativo viene risolto dalla cartella dell'INI. Il file richiede il profilo che lo ha cifrato con DPAPI `CurrentUser`. Per cambiare identità, macchina o password generare un nuovo file, aggiornare l'INI, verificare la connessione con l'identità di servizio e ritirare il file precedente. Proteggere anche INI, binari e script da modifiche non autorizzate. Chi può eseguire codice con l'identità dell'ETL può accedere al segreto.

Entrambi i metodi richiedono un certificato SQL Server attendibile con un nome corrispondente a `server`. La connessione iniziale e la riconnessione di P0.05-bis usano `Encrypt=True` e `TrustServerCertificate=False`. Il login SQL passa tramite `SqlCredential` separatamente dalla stringa di connessione. In caso di errore verificare nome, validità e catena del certificato, profilo Windows, file protetto e privilegi del login.

#### P1.05 – Rinnovo e verifica con l’account di servizio

**Prima del cambio** sospendere i lanci pianificati e attendere la conclusione delle esecuzioni attive. Annotare l’ultimo lotto pubblicato, il GUID e la cardinalità. Concordare con il DBA la finestra di intervento e verificare i [privilegi effettivi](Database/README.md#77-privilegi-di-esecuzione-p202) sul database di destinazione.

- **Login SQL**. Preparare con lo script del §12.1 un nuovo file locale con nome diverso, sotto il profilo che eseguirà l’ETL. Limitare la lettura del file a tale identità e agli amministratori autorizzati. Coordinare il cambio della password SQL con l’aggiornamento di `file_password`. Conservare il segreto fuori dall’INI, dalla riga di comando e dai log. Dopo il cambio sul server, ripristinare il solo percorso precedente lascia una credenziale obsoleta.
- **Autenticazione Windows**. Verificare che l’attività pianificata usi l’identità prevista e che il DBA l’abbia associata al ruolo ETL. Rimuovere `utente` e `file_password` dall’INI. Controllare anche le autorizzazioni ereditate dai gruppi.
- **Entrambi i metodi**. Verificare nome, validità e catena del certificato dalla macchina ETL. Se la connessione fallisce, correggere la configurazione o la fiducia nella CA mantenendo attiva la verifica TLS. Per un errore SQL 229 chiedere al DBA di verificare le autorizzazioni del ruolo sull’oggetto interessato, evitando assegnazioni amministrative.

**Dopo il cambio** avviare una prova controllata nello stesso contesto dello scheduler, con un lotto autorizzato e ancora da acquisire. L’ETL pubblica realmente il lotto. Un duplicato verifica la lettura dei lotti e le scritture nel registro tecnico. Controllare il codice di uscita. Con un account di verifica distinto controllare il GUID e la cardinalità nel [registro](#15-tracking-updates) e la corrispondenza di `UTENTI` con lo snapshot. Dopo la conferma ritirare il file precedente e riattivare lo scheduler.

In caso di errore lasciare sospesi i lanci, confrontare lo snapshot e i due registri con lo stato atteso e seguire [l’indicazione di recupero](#p102--recupero-dopo-un-errore). Per il verbale bastano data, modalità, esito, GUID e conteggi. Evitare nomi account, percorsi riservati, credenziali, file protetti e dati personali.

Il [collaudo automatico](Tests/P0.04-bis/README.md#p105--credenziali-e-privilegi-sql-server) usa profili locali temporanei e dati sintetici. Il riscontro sullo scheduler, sul certificato della rete operativa e sull’account di servizio rientra in [P1.06](ROADMAP.md#p106--collaudo-integrato-e-chiusura-di-p1).

### 12.2 Parametri del flusso

Per adeguare il file INI al tracciato SEPi esaminato, aggiungere alla sezione esistente `[AGGIORNAMENTI]`, senza duplicarla:

```ini
[AGGIORNAMENTI]
codifica_csv=windows-1252
separatore_terminale_csv=true
```

Entrambi i parametri sono obbligatori: in caso di assenza o valore non valido, il controllo della configurazione non consente l'avvio della procedura di importazione. I soli valori ammessi sono `windows-1252` e `utf-8` per la codifica, `true` e `false` per il separatore terminale (senza distinzione tra maiuscole e minuscole). Usare `false` solo per un tracciato effettivamente privo di delimitatore terminale. Non modificare la codifica senza verificare le caratteristiche del flusso.

Per abilitare il controllo della riduzione della cardinalità, aggiungere alla sezione esistente `[AGGIORNAMENTI]`, senza duplicarla, ad esempio:

```ini
[AGGIORNAMENTI]
riduzione_massima_cardinalita_percentuale=10
```

Il valore 10 è esclusivamente esemplificativo: non è un valore predefinito. Il parametro accetta un numero decimale nell'intervallo inclusivo da 0 a 100, con punto come separatore decimale (es. `12.5`). Un valore malformato o fuori intervallo blocca l'avvio; omettendo il parametro o lasciandolo vuoto si disabilita il confronto percentuale. La verifica della presenza di almeno un record rimane sempre obbligatoria.

> [!IMPORTANT]
> Gestire separatamente le configurazioni di sviluppo, collaudo e produzione. Escludere dal repository le credenziali e le informazioni riservate.

### 12.3 Consegna del CSV (P0.08)

> [!IMPORTANT]
> **Aggiornamento da P0.07.** Senza `modalita_consegna` l'ETL richiede un manifest per ogni nuovo lotto. SEPi fornisce attualmente il solo CSV. Per continuare a riceverlo aggiungere le righe seguenti alla sezione **esistente** `[AGGIORNAMENTI]` prima di aggiornare l'eseguibile. Non occorrono modifiche SQL.

```ini
modalita_consegna=solo_csv
stabilita_csv_secondi=60
```

**Consegna transitoria.** In assenza del manifest l'ETL verifica che siano trascorsi almeno 60 secondi dall'ultima modifica UTC del CSV. Il parametro facoltativo `stabilita_csv_secondi` accetta interi positivi. Il valore predefinito è 60. Un file recente, con data futura o aperto in scrittura, determina codice `1` senza attendere. Riprovare dopo il completamento della consegna. L'ETL verifica anche la dimensione, la data di modifica e la posizione finale al termine della lettura. Se nel frattempo è comparso il manifest, richiede un nuovo avvio. Il log riporta `controllo=solo_csv` e un avviso di garanzie ridotte prima del caricamento.

**Limite operativo.** Un file chiuso e stabile può essere incompleto. Con 100 record storici, una consegna troncata a 95 righe valide può superare una soglia di riduzione del 10%. Una copia può anche conservare la data di modifica originale. Concordare con chi trasferisce il flusso la scrittura in un file temporaneo, ad esempio `.csv.part`, e la rinomina al nome finale nella stessa cartella soltanto al termine del trasferimento. La soglia del §12.2 resta indipendente. Impostarla a 0 blocca anche le riduzioni legittime.

**Consegna con riscontro all'origine.** Il formato seguente è una proposta da concordare con il produttore. Per renderlo obbligatorio impostare `modalita_consegna=manifest` e rimuovere `stabilita_csv_secondi`. Anche in `solo_csv` un manifest presente ha precedenza. Se il controllo è illeggibile, incompleto o incoerente, l'ETL blocca il lotto. Le chiavi di consegna duplicate, le modalità vuote o sconosciute e la sezione `[AGGIORNAMENTI]` duplicata impediscono l'avvio.

Per `utenti_20261217_sepi.csv` il file di controllo adiacente si chiama `utenti_20261217_sepi.csv.manifest`. Usare un'unica riga ASCII senza BOM, al massimo 128 byte, con terminatore LF, CRLF o senza terminatore. I campi, in ordine, sono separati da `;`.

```text
SEPI1;yyyyMMdd;byte;record;sha256
```

- `SEPI1` identifica il formato. La data deve coincidere con il lotto selezionato.
- `byte` è la dimensione dell'intero file. `record` è il conteggio atteso dall'estrazione sul gestionale, escluse intestazione e righe bianche. Entrambi sono interi decimali positivi senza zeri iniziali.
- `sha256` contiene 64 cifre esadecimali calcolate sui byte originali, inclusi eventuale BOM e terminatori di riga. L'ETL calcola l'impronta sul flusso che alimenta il parser. Nel log `file_sha256` identifica invece il nome del file (§15.4).

Esempio per il produttore con un conteggio indipendente di 100 record. Eseguire lo [script PowerShell](Strumenti/Crea-ManifestCsv.ps1) sul CSV definitivo **prima del trasferimento**, mai sulla copia ricevuta. Lo script pubblica il manifest tramite rinomina e rifiuta la sovrascrittura.

```powershell
.\Strumenti\Crea-ManifestCsv.ps1 -Csv '.\utenti_20261217_sepi.csv' -Lotto 20261217 -RecordAttesi 100
```

Trasferire i due file con nomi temporanei. Nella cartella di arrivo pubblicare il manifest per primo e il CSV per ultimo mediante rinomina. Proteggere entrambi con permessi di scrittura riservati al mittente autorizzato. Chi può sostituire entrambi può anche ricalcolare l'impronta. SHA-256 da solo non autentica la provenienza.

In caso di errore di integrità, cercare `categoria=IntegritaSorgente`, verificare la consegna all'origine e ripetere sullo stesso lotto corretto. L'ETL restituisce `1` prima della transazione e non ripiega su un CSV precedente. Un lotto già registrato rimane un successo senza rilettura né scritture, anche se il manifest è stato archiviato. Per una rettifica di un lotto già pubblicato concordare un nuovo lotto.

#### P1.03 – Controlli sulla consegna

Per il tracciato osservato impostare `estensione=.txt`, `separatore_csv=;`, `separatore_terminale_csv=true` e `codifica_csv=windows-1252` nella sezione esistente `[AGGIORNAMENTI]`. Adeguare prefisso e suffisso al nome fornito. Con questa estensione il riscontro si chiama `.txt.manifest` e nel log il nome del CSV è protetto da `file_sha256`.

| Evento su un lotto nuovo | `manifest` | `solo_csv` |
|---|---|---|
| File ancora temporaneo, ad esempio `.txt.part` | Ignorato nella ricerca | Ignorato nella ricerca |
| CSV aperto in scrittura su Windows o record troncato con struttura non valida | Blocco | Blocco |
| Colonne mancanti, aggiuntive o duplicate | Blocco prima dei record | Stesso controllo |
| BOM incompatibile, sequenza UTF-8 non valida o incompleta a fine file | Blocco | Blocco |
| Cambio di codifica senza BOM con byte validi anche nella codifica configurata | Il manifest controlla i byte, il cambio può sfuggire | Il cambio può sfuggire |
| Manifest assente | Blocco | Solo file stabile, con avviso di garanzie ridotte |
| Manifest presente ma illeggibile, errato o incoerente | Blocco | Blocco anche se il file è stabile |
| File troncato dopo una riga completa | Blocco se il manifest descrive il file completo all’origine | Con manifest stesso controllo. Senza manifest il file può superare la soglia e venire caricato |
| Manifest arrivato dopo l’avvio della lettura senza riscontro | L’assenza iniziale ha già bloccato la lettura | Blocco se compare entro il controllo finale prima della scrittura. Verificare e rilanciare |
| CSV senza manifest modificato mentre l’ETL attende il blocco SQL | La modalità richiede il manifest | Blocco se il file è indisponibile, aperto in scrittura o è cambiata la dimensione o l’ultima modifica UTC |

**Limiti e recupero.** Un file temporaneo non partecipa alla selezione del lotto. Se manca qualunque nome definitivo valido, il processo restituisce `1`. I controlli sui byte non riconoscono tutti i cambi di codifica. Non correggere automaticamente accenti o punteggiatura. Verificare l’INI con il produttore se il testo visualizzato è inatteso.

In assenza di manifest, il controllo dell’ETL al termine della lettura viene ripetuto dopo l’attesa del blocco SQL e la verifica dello staging, appena prima di `PreparaCaricamento`. La verifica usa apertura, dimensione e data, senza una seconda lettura dei dati. Non rileva una sostituzione a parità di dimensione e data, né cambiamenti dopo l’ultimo controllo. Un manifest arrivato dopo il commit non riapre il lotto. Confrontare il registro con il riscontro all’origine e, se serve una rettifica, concordare un nuovo lotto. La soluzione affidabile resta la pubblicazione del manifest prima del file definitivo.

### 12.4 Timeout SQL (P1.01)

Gli INI precedenti rimangono validi. Per cambiare uno o entrambi i limiti, aggiungere le chiavi desiderate alla sezione `[DATABASE]` esistente, con autenticazione Windows o SQL. I valori qui riportati sono i predefiniti.

```ini
timeout_preparazione_secondi=60
timeout_copia_secondi=120
```

Ogni valore deve essere un **intero da 1 a 3600 secondi**, in cifre senza segno. Gli spazi esterni sono ammessi. Una chiave assente mantiene il proprio predefinito. Duplicati anche con maiuscole diverse, campi vuoti, zero, decimali o valori fuori intervallo producono `1` con `categoria=Configurazione` su standard error, prima di aprire il log o connettersi. Il timeout di copia e il relativo `copia_ms` comprendono la creazione della temporanea, la serializzazione, tutti i gruppi di `CaricaStaging`, la verifica e il trasferimento finale con `InserisciUtenze`. A ogni chiamata viene assegnato il tempo residuo arrotondato al secondo superiore, con verifica del tempo complessivo al ritorno. Il cronometro di copia si ferma durante il ricontrollo del file e la preparazione. Se lo staging fallisce prima di quest’ultima, il log contiene `copia_ms` senza `preparazione_ms`.

| Operazione nel log | Limite | Cosa verificare |
|---|---:|---|
| `connessione` | 15 s | Raggiungibilità e risposta del server |
| `registro_esecuzioni_connessione`, `registro_esecuzioni` | 5 s per la connessione e 5 s per il comando | Disponibilità del registro tecnico e [recupero dell’esito locale](Documentazione/P2.04/README.md#appoggio-locale-e-recupero-amministrativo) |
| `blocco` | 10 s per `sp_getapplock` | Eventuale pubblicazione concorrente |
| `preparazione` | 60 s configurabili | Blocchi su `UTENTI` e durata della cancellazione |
| `copia` | 120 s configurabili | Volume, rete, trigger e carico SQL |
| `verifica_commit_connessione`, `verifica_commit_blocco`, `verifica_commit_lettura` | 5, 10 e 15 s rispettivamente | Riscontro manuale del commit prima di un nuovo tentativo (§6.3) |

I comandi ordinari mantengono il limite di 30 s di `System.Data.SqlClient`. Se scade il comando che invoca `sp_getapplock` prima di riceverne l'esito, il log riporta quel limite. I timeout del provider valgono per le singole operazioni. La durata del processo include anche lettura del CSV, comunicazione con il server, riconciliazione, eventuale rollback e verifica del commit.

**Taratura dello scheduler.** Confrontare `preparazione_ms`, `copia_ms` e `durata_ms` dei lotti ordinari e più grandi nella fascia di esecuzione prevista. Consultare le [misure sintetiche e i margini](Tests/P0.04-bis/README.md#p101--timeout-e-volumi). Verificare che la durata massima concessa all'attività lasci tempo per il recupero. L'orario di avvio e la frequenza giornaliera da soli non determinano questa durata.

Per stimare i volumi da uno ZIP già disponibile, eseguire localmente dalla radice del repository il comando seguente. Usare un archivio contenente solo i flussi desiderati. L'opzione `-Estensione .txt` seleziona i file di testo delimitati. Ometterla per i file `.csv`.

```powershell
.\Strumenti\Misura-VolumiCsv.ps1 -Archivio '.\Flussi.zip' -Estensione .txt
```

Lo [strumento](Strumenti/Misura-VolumiCsv.ps1) legge i file selezionati in Windows-1252 (opzione `-Codifica utf-8` per UTF-8), esclude intestazione e righe bianche e restituisce i soli dati aggregati, senza estrarre i file. Il conteggio serve alla taratura. La validazione ETL e il riscontro indipendente del manifest rimangono separati.

## 13. Running the ETL process

### 13.1 Manual execution

Dalla cartella di compilazione, avviare l'applicazione console in PowerShell.

```powershell
.\ETL.TariUtentiSepi.exe -a
```

Leggere `$LASTEXITCODE` subito dopo il comando. Il log distingue un nuovo caricamento da un lotto già acquisito.

### 13.2 Scheduled execution

Use `ETL.TariUtentiSepi.exe -a -p` for scheduled runs. The `-p` flag marks log entries with `|P|`. Both modes use the same exit codes. If a PowerShell script launches the process, pass the result back to the scheduler.

```powershell
& "$PSScriptRoot\ETL.TariUtentiSepi.exe" -a -p
exit $LASTEXITCODE
```

Use a dedicated service account with limited permissions, manage concurrent runs, check the outcome of each run, and log events and anomalies.

### 13.3 Exit codes

| Exit code | Outcome |
|---:|---|
| `0` | New snapshot committed and acknowledged, or latest batch already recorded. Both require a successful attempt record and log. The help command `-?` also returns `0`. |
| `1` | Invalid arguments or configuration, unavailable log or database, inaccessible input directory, or no valid batch file. |
| `1` | Missing required manifest, failed source integrity check or unstable input file (§12.3). |
| `1` | The mandatory attempt record could not be confirmed, including after a successful commit. Check the GUID and recovery instructions before any retry. |
| `1` | Batch lookup, CSV reading or validation, record count check, data loading, transaction or cleanup failed. |
| `1` | SQL connection, preparation, batch loading or commit verification timed out (§12.4). |
| `1` | Failed to acquire the application lock, unrecorded batch older than a published batch, or row count or registry mismatch. |

The ETL checks the most recent valid file name matching the configured prefix, an eight-digit `yyyyMMdd` date, suffix and extension. If that batch is already in `UTENTI_AGGIORNAMENTI`, it skips older files. If the initial registry query fails, it stops before reading the CSV or replacing data. A batch that another process commits during CSV validation also returns `0` after the technical record is saved. Neither case changes the snapshot or the batch history.

A successful run ends with `CONCLUSIONE PROCEDURA`. On failure, check standard error and the log, when available, for `FALLIMENTO PROCEDURA`. A failure after a confirmed commit, such as a log write error, returns `1` and reports the committed batch. If the commit acknowledgement is lost, the ETL returns `1` even when a fresh SQL session confirms publication. Check the recovery message and attempt ID before retrying (§6.3).

## 14. Error handling and data integrity

### 14.1 Main error categories

| Category | Examples |
|---|---|
| Configuration | Missing or invalid parameters |
| File system | Missing, inaccessible, or incomplete file |
| Format | CSV file does not match the expected layout |
| Validation | Incompatible values or values that exceed the maximum length |
| Connection | Database unreachable |
| Authorization | Insufficient permissions |
| Data loading | Failed to insert records |
| Concurrency | Application lock timeout or stale unrecorded batch |
| Integrity | Row count mismatch or missing or inconsistent registry entry |
| Transaction | Failed to commit the transaction |
| Attempt record | SQL Server did not confirm the write. Check the publication evidence and the local recovery file. |

### 14.2 Transactional integrity

The ETL publishes the snapshot and registers the batch in a single transaction. Before commit it attempts to roll back incomplete changes. If rollback or publication cannot be confirmed, suspend retries and follow the [recovery instructions](#p102--recupero-dopo-un-errore). Batch checks prevent duplicate imports even when runs overlap.

## 15. Tracking updates

The `UTENTI_AGGIORNAMENTI` table stores the batch date, row count, timestamp and attempt ID. Run these checks with a separate, authorized read-only account. The ETL account has only `EXECUTE` on the application schema.

The [attempt register](Documentazione/P2.04/README.md) tracks each run in `UTENTI_ESECUZIONI`. An open record can coexist with a committed batch. Check the GUID in both tables and the scheduler output before deciding how to recover.

### 15.1 Update history

```sql
SELECT aggiornamento, cardinalita, data_ora, id_esecuzione
FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
ORDER BY data_ora DESC, aggiornamento DESC;
```

### 15.2 Latest batch by file date

```sql
SELECT TOP (1) aggiornamento, cardinalita, data_ora, id_esecuzione
FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
ORDER BY aggiornamento DESC;
```

### 15.3 Row count in the `UTENTI` table

```sql
SELECT COUNT_BIG(*) AS cardinalita
FROM tari_utenti_sepi.UTENTI;
```

After a successful full replacement, this count should equal the latest recorded batch size. Run both checks while no new load is in progress to avoid comparing different snapshots.

### 15.4 Application event logging

P0.07 assigns a new GUID to each import run, including retries and duplicates. Each event includes local date and time, the existing manual or scheduled marker, `esecuzione` and elapsed milliseconds (`durata_ms`) from a monotonic timer. After file selection, events also identify the batch (`lotto`) and file. The help command does not start an import.

The event reports preparation in `preparazione_ms` and the combined time spent staging and copying to the destination in `copia_ms`. An operation that never started has no duration field. A timeout also records the operation, the limit in seconds and the observed elapsed time. For example, `timeout operazione=copia limite_s=4 attesa_ms=4116` identifies the batch loading limit in a test. Use `durata_ms` for the overall elapsed time.

A successful publication stores the same GUID in `UTENTI_AGGIORNAMENTI.id_esecuzione`. To investigate an incident, filter the log by `esecuzione=` and the full GUID, then use that GUID in the query below. Runs that skip a duplicate or roll back leave the registry unchanged. Earlier entries can have a null GUID. A missing row alone does not establish whether retrying is safe. Follow §6.3 if the commit acknowledgement was lost.

```sql
DECLARE @id uniqueidentifier = '7ee45cd4-89bb-4622-9883-e833ba87dc61';
SELECT aggiornamento, cardinalita, data_ora, id_esecuzione
FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
WHERE id_esecuzione = @id;
```

The final event reports `codice` (§13.3) and four counters. For example, a malformed record after two valid records produces `codice=1 categoria=Validazione lette=3 validate=2 caricate=0 scartate=1`.

| Field | Meaning |
|---|---|
| `lette` | Complete nonblank data rows read, excluding the header. Parsing stops at the first invalid record. |
| `validate` | Rows that passed individual validation, including those validated before a later failure. |
| `caricate` | Rows published by this run. Zero for a duplicate or a successful rollback. A confirmed commit retains its count even if the run returns 1. `incerto` means the outcome could not be established. |
| `scartate` | Data rows read that failed validation. Unread rows, blank lines, header errors and a rollback do not count as rejected records. |

Failure events include `categoria`. Check startup and access problems under `Argomenti`, `Configurazione`, `Log`, `Connessione` or `Autorizzazione` (SQL permission error 229). Input failures use `Ricerca`, `Lettura`, `Validazione` or `IntegritaSorgente` (§12.3). Database operations use `Registro`, `Concorrenza`, `Integrita`, `Caricamento`, `Commit`, `Rollback` or `Rilascio`. Check standard error if configuration failed or the log was unavailable.

Only technical CSV names made up of the batch date, separators (`-`, `_`, `.`) and the words `test`, `sepi`, `tari`, `utenti`, `utenze` or `aggiornamento` appear in `file`. Otherwise `file_sha256` identifies the exact base name encoded in UTF-8. This fingerprint cannot verify file contents. Neither the directory nor CSV values belong in the log. Restrict access to the log and apply the Municipality’s retention policy.

When upgrading from `v1.1.0-alpha.3`, check any log readers that expect the message immediately after the launch marker. The new fields precede the message. P0.07 requires no changes to the database or INI.

## 16. Security and personal data protection

The ETL process handles the personal data of taxpayers in the Municipality of Pisa. Processing must comply with Regulation (EU) 2016/679 (GDPR), Italian Legislative Decree No. 196 of 30 June 2003, as amended, and the Municipality’s organizational rules and information security policies.

### 16.1 Security principles

Take the following measures to ensure the confidentiality, integrity, and availability of information.

- Apply the principle of least privilege and keep installation permissions separate from runtime permissions.
- Protect credentials, data exchange files, communications with the database, and backups.
- Log operations and comply with the retention periods set by the Municipality.

### 16.2 Repository protection

> [!CAUTION]
> Do not publish real personal data, production CSV feeds, credentials, cryptographic keys, confidential connection strings, or logs containing personal data.

Use synthetic or properly anonymized data for development, testing, and demonstrations.

## 17. Development status

**[Fase 3](ROADMAP.md) · [P2.04](Documentazione/P2.04/README.md).** Il registro SQL conserva i tentativi separatamente dalle pubblicazioni e prevede un recupero amministrativo degli esiti locali. Tutti gli accessi allo schema applicativo passano dalle procedure con il solo `EXECUTE`.

**Fase 1 chiusa** con [`v1.1.0-alpha.6`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.6). Le [conferme successive al verbale](ROADMAP.md#punto-di-partenza) completano le verifiche operative di P0.

**[Fase 2](ROADMAP.md#fase-2--consolidamento-dellaffidabilità) chiusa** con [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.7). Le PR #16–#21 hanno consolidato timeout, formato delle date, gestione degli errori, validazione della consegna, concorrenza e sicurezza SQL.

**P1.06 · Collaudo integrato.** La candidata `57f760b` ha superato [689 prove automatiche](Tests/P1.06/README.md), incluse 322 su SQL Server 2022. Il 20 dicembre 2026 è stato confermato il successo del collaudo operativo.

| Componente | Stato |
|---|---|
| Soluzione Visual Studio e progetto C# | Predisposti |
| Schema SQL Server, tabelle e indici | Definiti negli script DDL |
| Metadati SQL e documentazione del database | Disponibili |
| Sicurezza delle connessioni e privilegi | Autenticazione Windows o SQL con DPAPI, TLS, ruolo con il solo `EXECUTE` sulle procedure dello schema e [rinnovo delle credenziali](#p105--rinnovo-e-verifica-con-laccount-di-servizio) (P0.06 e P1.05) |
| Configurazione operativa | Lettura INI disponibile; codifica e separatore terminale obbligatori (P0.03-bis); controllo percentuale della cardinalità configurabile |
| Acquisizione del CSV e validazione del tracciato | Controllo delle 30 colonne e della codifica. [Specifiche da confermare](#54-caratteristiche-del-tracciato) con SEPi |
| Integrità del file sorgente | Manifest con verifica del lotto, dimensione, SHA-256 e conteggio. Modalità transitoria esplicita per il solo CSV (P0.08, §12.3) |
| Migrazione di `UTENTI` | [Aggiornamento a tabella vuota](Database/README.md#78-aggiornamento-p009) e [conversione dello snapshot esistente](Database/README.md#79-aggiornamento-p009-bis) |
| Elaborazione dei record | Conversione e controllo di NCF, superficie e date di occupazione (P0.09 e P1.01-bis, §6.2) |
| Caricamento e gestione delle transazioni | Blocco esclusivo, staging verificato e rollback (P2.03, §6.3) |
| Registro delle esecuzioni | [Registro tecnico obbligatorio e recupero locale](Documentazione/P2.04/README.md) (P2.04) |
| Registrazione degli aggiornamenti | Riconciliazione di CSV, tabella e registro prima del commit (P0.05) |
| Errore durante il commit | Verifica del tentativo su una nuova sessione SQL, senza nuovo caricamento (P0.05-bis) |
| Logging applicativo e codici di uscita | Esito e codici di uscita (§13.3), identificativo comune al registro SQL, durata, conteggi, categoria e [indicazioni di recupero](#p102--recupero-dopo-un-errore) (P0.07 e P1.02) |
| Test automatici | [Parser e cardinalità](Tests/P0.03/) e [propagazione degli esiti](Tests/P0.04/) |
| Collaudo di integrazione | [404 prove di integrazione](Tests/P0.04-bis/) su SQL Server 2022 Express, compatibilità 160 |
| Collaudo funzionale nell’ambiente operativo | Concluso con successo per le Fasi 1 e 2 |

## 18. Technical documentation

| Document | Contents |
|---|---|
| [Database/README.md](Database/README.md) | Database architecture, installation, and maintenance |
| [CreazioneSchema.sql](Database/DDL/CreazioneSchema.sql) | Application schema definition |
| [CreazioneTabelle.sql](Database/DDL/CreazioneTabelle.sql) | Tables, indexes, constraints, and extended properties |
| [CreazioneStoredProcedure.sql](Database/DDL/CreazioneStoredProcedure.sql) | ETL stored procedures and schema-level EXECUTE grant |

The `MS_Description` extended properties document the schema and columns directly in SQL Server.

## 19. Author and ownership

The software is developed by [Dr. Andrea Sbrana](https://github.com/andreasbrana), Head of the Environmental Information System (SIA) at the Municipality of Pisa.

Copyright © 2026 Municipality of Pisa (Comune di Pisa).

## 20. License

The software is distributed under the terms of the **GNU Affero General Public License, version 3 or later (AGPL-3.0-or-later)**.

You may use, study, modify, and redistribute the software in accordance with the terms of the license.

The software is distributed in the hope that it will be useful, but without any warranty, even the implied warranty of merchantability or fitness for a particular purpose.

The full license text is available in the [LICENSE](LICENSE) file. The license covers the source code and its documentation. Publishing the software does not make the personal data processed by the application public.
