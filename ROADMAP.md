# Roadmap degli interventi

## Fase 3 · Evoluzione architetturale

**P2.01 conclusa con la [PR #23](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/23).** Il punto di partenza è [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/tree/v1.1.0-alpha.7), con [P1 conclusa](#fase-2--consolidamento-dellaffidabilità). Il [progetto architetturale](Documentazione/P2.01/README.md) distingue i principi approvati dalle ipotesi per gli interventi successivi. P2.01 non modifica il programma, il database o la distribuzione.

L’obiettivo di P2 è rendere verificabile ogni passaggio dal file SEPi allo snapshot del SIA, conservando la pubblicazione atomica e gli esiti per lo scheduler. Il piano proposto procede per interventi separati.

| Ordine | Intervento | Risultato da verificare |
|---|---|---|
| [P2.01](Documentazione/P2.01/README.md) | Analisi e progettazione architetturale | Responsabilità e dipendenze documentate. Approvate le tre decisioni architetturali per la separazione delle fasi ETL. |
| [P2.02](Documentazione/P2.02/README.md) | Separazione delle fasi ETL | Trasformazione provabile senza database. Il pubblicatore accetta solo un lotto validato. Solo `EXECUTE` sullo schema. Invariati dati, INI ed esiti per lo scheduler. |
| [P2.03](Documentazione/P2.03/README.md) | Staging SQL | Dati intermedi isolati per tentativo e verificati prima di sostituire lo snapshot. Rollback, trigger e concorrenza collaudati. |
| [P2.04](Documentazione/P2.04/README.md) | Registro delle esecuzioni | Identificazione dei tentativi, inclusi duplicati e interruzioni, separata dal registro dei lotti pubblicati. |
| [P2.05](Documentazione/P2.01/Transizione.md#p205--logging-strutturato) | Logging strutturato | Eventi correlabili per GUID, privi di dati personali e con un solo riepilogo finale per tentativo concluso. |
| [P2.06](Documentazione/P2.01/Transizione.md#p206--riconciliazione-estesa) | Riconciliazione estesa | Rilevate alterazioni di contenuto e ripetizioni anche a parità di conteggio. |
| [P2.07](Documentazione/P2.01/Transizione.md#p207--tipizzazione-progressiva) | Tipizzazione progressiva | Regole approvate campo per campo, impatto sullo storico e recupero verificati. |
| [P2.08](Documentazione/P2.01/Transizione.md#p208--chiusura) | Collaudo integrato e chiusura di P2 | Candidata identificata, regressioni ed evoluzioni verificate, riscontro operativo e verbale di chiusura. |

### P2.01 – Analisi e progettazione architetturale

1. [Stato attuale](Documentazione/P2.01/Stato-attuale.md) con percorso del lotto, dipendenze nel codice, vincoli SQL e matrice degli esiti.
2. [Progetto architetturale](Documentazione/P2.01/README.md#dipendenze-consentite) con componenti, contratti, alternative e responsabilità sulla transazione.
3. [Transizione e collaudo](Documentazione/P2.01/Transizione.md) con ordine delle modifiche, prove di equivalenza e ritorno alla versione precedente.

**Decisioni approvate.** Il responsabile ha confermato le [tre scelte di progetto](Documentazione/P2.01/README.md#decisioni-approvate).

### P2.02 – Separazione delle fasi ETL

**Integrata con la [PR #24](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/24).** [P2.02](Documentazione/P2.02/README.md) applica le tre decisioni di P2.01 e il nuovo vincolo di sicurezza del servizio. Tutto l’accesso al database passa da procedure con il solo `EXECUTE` sullo schema, compresa la verifica del commit. L’[aggiornamento coordinato](Database/README.md#77-privilegi-di-esecuzione-p202) modifica procedure e permessi del ruolo. Conserva tabelle, formati ed esiti di P1.

### P2.03 – Staging SQL

**Integrato con la [PR #25](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/25).** Lo [staging locale](Documentazione/P2.03/README.md) mantiene una sola transazione e il solo `EXECUTE` sullo schema. Prima di sostituire lo snapshot verifica progressivi, GUID, transazione e conteggio, quindi ripete il controllo della consegna. Il [collaudo](Tests/P0.04-bis/README.md#p203--staging-sql) verifica isolamento, errori prima della cancellazione, gruppi da 10.000 righe, timeout e rollback. [Eseguibile e procedure](Database/README.md#installazione-e-aggiornamento-a-p204) vanno aggiornati insieme.

### P2.04 – Registro delle esecuzioni

Il [registro SQL](Documentazione/P2.04/README.md) conserva i tentativi con lo stesso GUID di log e pubblicazione. Le scritture tecniche sono obbligatorie e separate dalla transazione dei dati. Anche i duplicati producono una traccia. Il [recupero amministrativo](Strumenti/Recupera-Esecuzione.ps1) verifica destinazione e GUID senza cancellare i file locali. Il [collaudo](Tests/P0.04-bis/README.md#p204--registro-delle-esecuzioni) distingue il codice dello scheduler dall’evidenza del commit.

Logging strutturato, riconciliazione estesa e tipizzazione restano interventi distinti. Il cambio di framework, il formato SDK-style e `Microsoft.Data.SqlClient` restano nella Fase 4 (P3).

---

## Fase 2 · Consolidamento dell’affidabilità

**Fase 2 chiusa il 20 dicembre 2026 con [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.7).** Il [verbale P1.06](Tests/P1.06/README.md) documenta gli interventi integrati con le PR #16–#21, le prove automatiche e la conferma del collaudo operativo. La [PR #22](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/22) formalizza la chiusura.

L’obiettivo è proteggere l’ultimo snapshot valido in caso di rallentamenti, errori o esecuzioni concorrenti. Lo scheduler continua a ricevere `0` per il successo e `1` per il fallimento. In caso di errore il log deve consentire all’operatore di distinguere un rollback riuscito, una pubblicazione già confermata e un esito incerto.

### Punto di partenza

La Fase 1 è chiusa con [`v1.1.0-alpha.6`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.6) sul commit [`d947eb2`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/d947eb27e6c85836d74ecb99c68a74a795971d11). Le **438 prove automatiche** sono riuscite. La [build Windows](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50454040388) ha superato 192 prove del parser e 74 degli esiti. Il [collaudo SQL Server 2022](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50455625427) ha superato 172 prove di integrazione.

**Integrazione al verbale di chiusura P0.** Dopo la pubblicazione del tag sono state confermate la revoca del precedente token presso Telegram e la conclusione con successo del collaudo nell’ambiente operativo. Entrambe le verifiche residue di P0 sono chiuse.

### Ordine degli interventi

| Ordine | Intervento | Risultato da verificare |
|---|---|---|
| [P1.01](#p101--gestione-dei-timeout-e-prevenzione-dei-blocchi-indefiniti) | Gestione dei timeout e prevenzione dei blocchi indefiniti | L’ETL esce autonomamente se la preparazione o la copia massiva supera il tempo previsto. |
| [P1.01-bis](#p101-bis--formato-delle-date-di-occupazione) | Formato delle date di occupazione | L’ETL accetta solo date di occupazione in formato `gg-MM-aaaa` nei CSV SEPi. |
| [P1.02](#p102--gestione-delle-eccezioni-e-indicazioni-per-il-recupero) | Gestione delle eccezioni e indicazioni per il recupero | L’operatore distingue quando riprovare, quando correggere la causa e quando verificare il commit. |
| [P1.03](#p103--validazione-del-csv-e-consegna-sepi) | Validazione del CSV e consegna SEPi | Il tracciato e le due modalità di consegna hanno criteri di accettazione riproducibili. |
| [P1.04](#p104--concorrenza-e-ripresa-dopo-uninterruzione) | Concorrenza e ripresa dopo un’interruzione | Una seconda esecuzione può ripartire senza duplicare il lotto o sovrascrivere dati più recenti. |
| [P1.05](#p105--credenziali-e-privilegi-sql-server) | Credenziali e privilegi SQL Server | Il rinnovo delle credenziali è verificabile con l’identità di servizio e i soli privilegi previsti. |
| [P1.06](#p106--collaudo-integrato-e-chiusura-di-p1) | Collaudo integrato e chiusura di P1 | Una versione candidata supera le regressioni e le prove operative della Fase 2. |

Ogni intervento estende le protezioni di P0 con prove mirate nella stessa PR. P1.02 utilizza gli esiti definiti in P1.01. P1.04 li verifica con più sessioni SQL. P1.06 riunisce i risultati degli interventi precedenti.

### P1.01 – Gestione dei timeout e prevenzione dei blocchi indefiniti

Il blocco applicativo impedisce due caricamenti simultanei. Dopo averlo acquisito, l’ETL può ancora restare in attesa di una tabella occupata o del completamento della copia massiva. In entrambi i punti la versione di partenza consente un’attesa illimitata mentre la transazione è aperta.

#### Tempi di attesa in alpha.6

| Operazione | Limite attuale | Riferimento |
|---|---:|---|
| Connessione iniziale | 15 s | [AccessoDatabase.cs](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/AccessoDatabase.cs#L86-L106) |
| Blocco applicativo | 10 s | [Utenze.cs](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Utenze.cs#L564-L580), `sp_getapplock` |
| Comandi SQL ordinari | 30 s, predefiniti da `System.Data.SqlClient` | [Database.cs](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Database.cs#L130-L137) e [Utenze.cs](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Utenze.cs) |
| Preparazione di `UTENTI` | **Illimitato** | [`CancellaDati`](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Utenze.cs#L77-L86), `CommandTimeout = 0` |
| Copia massiva | **Illimitato** | [`InserisceDati`](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Utenze.cs#L174-L189), `BulkCopyTimeout = 0` |
| Riscontro dopo perdita della risposta al commit | 5 s per riconnettersi, 10 s per il blocco, 15 s per la query | [Utenze.Commit.cs](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.6/ETL.TariUtentiSepi/Classi/Utenze.Commit.cs#L42-L60) |

I timeout si applicano alle singole operazioni. La durata complessiva dipende anche dalla lettura del CSV, dalla rete, dal rollback e dall’eventuale verifica del commit. Il limite di 60 secondi del [programma di collaudo](Tests/P0.04-bis/Program.cs) serve a interrompere una prova bloccata. Per i casi di timeout scegliere limiti di prova brevi, lasciando tempo per il rollback e l’uscita del processo.

#### Decisioni di P1.01

1. **Configurazione.** Le [chiavi opzionali](README.md#124-timeout-sql-p101) `timeout_preparazione_secondi` e `timeout_copia_secondi` accettano da 1 a 3600 secondi. I predefiniti sono rispettivamente 60 e 120 secondi. Un errore di configurazione ferma l’avvio prima dell’accesso SQL.
2. **Taratura.** Le [misure su SQL Server 2022](Tests/P0.04-bis/README.md#p101--timeout-e-volumi) distinguono sostituzioni di 66.820 e 100.000 righe sintetiche di circa 220 byte ciascuna. Il primo volume approssima il massimo del campione disponibile. Prima della distribuzione verificare i tempi sulla rete operativa e il limite effettivo dello scheduler.
3. **Gestione dell’errore.** Distinguere il timeout di connessione, l’attesa del blocco, la preparazione, la copia e la verifica del commit. Registrare operazione, limite, durata e identificativo dell’esecuzione, senza credenziali, percorsi o valori del CSV. Mantenere i [codici di uscita](README.md#133-exit-codes).
4. **Integrità.** Se il timeout precede l’invio del commit, tentare il rollback dell’eventuale transazione aperta e rilasciare la sessione. Se il ripristino non è verificabile, segnalare l’incertezza. Se manca la risposta a un commit già inviato, applicare [P0.05-bis](README.md#p005-bis--gestione-dellincertezza-dellesito-del-commit) senza ripetere automaticamente il caricamento o il commit.

#### Prove di accettazione

Eseguire le prove di processo in modalità manuale (`-a`) e pianificata (`-a -p`). Per i blocchi SQL usare un database temporaneo con dati sintetici e attese controllate. Impostare limiti diversi per preparazione e copia, così da rilevare anche uno scambio dei due parametri. Dopo l’uscita dell’ETL e il rilascio dei blocchi di prova, verificare da una seconda sessione le righe di `UTENTI`, il registro `UTENTI_AGGIORNAMENTI` e la disponibilità del blocco applicativo.

| Prova | Esito atteso |
|---|---|
| INI precedente, limiti validi e valori ai due estremi ammessi | Avvio riuscito con limiti finiti. Un lotto valido si pubblica una volta con codice `0`. |
| Parametro presente ma non valido | Codice `1` in configurazione, senza tentativi di connessione. |
| Il server non risponde alla negoziazione iniziale | Codice `1` in connessione dopo il limite di 15 s, nessuna scrittura. |
| Un’altra sessione trattiene il blocco applicativo oltre i 10 s | Codice `1` in concorrenza. La preparazione non inizia. |
| Una sessione trattiene un blocco incompatibile con `PreparaCaricamento` | Scade il limite di preparazione. Codice `1`, snapshot e registro invariati. |
| Copia rallentata dopo la cancellazione, anche oltre il primo batch di 10.000 righe | Scade il limite di copia. Codice `1`, rollback di tutti i batch e ripristino delle due tabelle. |
| Rimozione del blocco e rilancio dello stesso lotto | Una sola pubblicazione con codice `0`. Il successivo duplicato restituisce `0` senza scritture. |
| Perdita della risposta al commit e timeout nella verifica | Codice `1`, esito incerto, nessun secondo tentativo automatico. |

**Criterio di chiusura di P1.01.** Le prove devono identificare il limite scaduto, verificare l’uscita autonoma entro il margine di prova documentato e dimostrare l’integrità dello snapshot. Se il collaudo deve terminare forzatamente l’ETL, la prova fallisce.

### P1.01-bis – Formato delle date di occupazione

I flussi SEPi esaminati usano il trattino per le date di occupazione. Il parser di P0.09 richiedeva la barra e respingeva questi lotti prima del caricamento.

Applicare il formato esatto `gg-MM-aaaa` a entrambe le [date nel CSV](README.md#p009--ncf-superficie-e-date-di-occupazione). Mantenere l’inizio obbligatorio e la fine facoltativa, uguale o successiva all’inizio. Lasciare invariati i tipi SQL e la [migrazione delle date testuali già archiviate](Database/README.md#79-aggiornamento-p009-bis).

**Criterio di chiusura di P1.01-bis.** Verificare [formato e calendario](Tests/P0.03/) e provare su [SQL Server 2022](Tests/P0.04-bis/) entrambe le modalità di caricamento. Una data errata anche dopo una riga valida deve produrre codice `1` e lasciare invariati snapshot e registro. Il rilancio dello stesso lotto corretto deve riuscire.

### P1.02 – Gestione delle eccezioni e indicazioni per il recupero

Estendere la [classificazione degli errori](ETL.TariUtentiSepi/Classi/Esecuzione.cs) ai guasti concatenati. Una causa secondaria, come un errore nel rilascio della connessione, deve lasciare riconoscibili l’errore iniziale e l’eventuale pubblicazione già confermata.

**Accettazione.** Simulare errore SQL seguito da rollback fallito, log indisponibile dopo il commit e disconnessione durante la verifica. Controllare un unico esito finale, i conteggi, la riservatezza e l’indicazione operativa anche su standard error se il log è indisponibile. Documentare per ciascun caso se occorre correggere la causa, riprovare o verificare manualmente il lotto.

#### Decisioni di P1.02

- Conservare i codici dello scheduler, la categoria, l’identificativo e i contatori. Aggiungere all’esito negativo una sola [indicazione operativa](README.md#p102--recupero-dopo-un-errore) basata sullo stato del lotto e sui codici di errore.
- Mantenere visibile la causa iniziale anche in caso di guasti al rollback, al rilascio o al log. Dare priorità allo stato della pubblicazione e sospendere i rilanci in caso di incertezza.
- Eseguire le [prove sugli esiti](Tests/P0.04/Recupero.cs) e il [collaudo SQL Server 2022](Tests/P0.04-bis/Recupero.cs) con `-a` e `-a -p`. Verificare da una sessione indipendente snapshot, registro e identificativo del tentativo.

### P1.03 – Validazione del CSV e consegna SEPi

Confrontare le specifiche disponibili con il [tracciato osservato](README.md#62-transform--elaborazione-e-validazione). Distinguere le convenzioni confermate da SEPi da quelle ancora da concordare. Conservare le regole P0.09 per numeri, zeri iniziali e identificativi catastali e il formato delle date di P1.01-bis. Ogni variazione richiede una decisione esplicita sul dato interessato.

**Accettazione.** Provare consegna parziale, cambio di codifica, colonne mancanti o aggiuntive, manifest tardivo e file troncato dopo una riga completa. Documentare quali anomalie intercetta ciascuna [modalità di consegna](README.md#123-consegna-del-csv-p008). In `solo_csv` un file stabile può essere incompleto. Verificare l’avviso di garanzie ridotte. Un manifest presente ma errato deve bloccare il lotto prima della scrittura.

#### Decisioni di P1.03

- Richiedere esattamente le [30 colonne attese](README.md#54-caratteristiche-del-tracciato), in qualunque ordine. Rifiutare le colonne aggiuntive prima di leggere i record. Conservare le regole sui valori originali.
- Verificare anche la sequenza finale UTF-8. In `solo_csv` senza manifest ripetere il controllo di consegna dopo l’attesa del blocco SQL e prima di modificare i dati.
- Confrontare le [garanzie delle due modalità](README.md#p103--controlli-sulla-consegna) tramite [prove su SQL Server 2022](Tests/P0.04-bis/TracciatoSepi.cs). Resta aperta con SEPi la formalizzazione delle caratteristiche osservate e di un riscontro indipendente all’origine.

### P1.04 – Concorrenza e ripresa dopo un’interruzione

Estendere le [prove di concorrenza](Tests/P0.04-bis/ConcorrenzaERiconciliazione.cs) al caso in cui il processo che detiene il blocco fallisce durante la copia mentre un secondo processo attende.

**Accettazione.** Ripetere con lotti uguali e diversi. Verificare che i blocchi siano rilasciati, che ogni lotto sia registrato al massimo una volta e che lo snapshot corrisponda per intero al lotto più recente pubblicato. Se il secondo processo esaurisce l’attesa, verificare anche il successivo rilancio controllato.

#### Decisioni di P1.04

- Nelle [prove su SQL Server 2022](Tests/P0.04-bis/Ripresa.cs) interrompere la sessione del titolare durante il secondo batch. Verificare nelle viste di gestione SQL che il secondo processo attenda il primo.
- Provare il subentro e la scadenza dei 10 secondi sullo stesso file e su un lotto più recente. Correlare il GUID del processo che pubblica con il registro e controllare tutte le righe dello snapshot.
- Prima del [rilancio controllato](README.md#p104--ripresa-dopo-uninterruzione-con-due-processi) verificare il rilascio del blocco e confrontare entrambe le tabelle con lo stato iniziale. Mantenere il rilancio a carico dell’operatore.

### P1.05 – Credenziali e privilegi SQL Server

Verificare il rinnovo delle credenziali SQL protette con DPAPI e l’esecuzione con autenticazione Windows. Mantenere TLS con verifica del certificato e il [ruolo ETL dedicato](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Database/README.md#77-privilegi-di-esecuzione-p006).

**Accettazione.** Provare il profilo Windows errato, il file DPAPI non utilizzabile, il certificato non attendibile e la mancanza di un privilegio necessario. Ogni errore deve impedire la pubblicazione senza ripiego su altre credenziali. Verificare il successivo avvio con l’identità corretta, senza divulgare segreti o ampliare i privilegi. Distinguere le prove sul runner dai controlli sull’account di servizio.

#### Decisioni di P1.05

- Verificare la rotazione di un login SQL temporaneo con lo [script distribuito](Strumenti/Proteggi-PasswordSql.ps1) e un [secondo profilo Windows](Tests/P0.04-bis/ProfiloWindows.cs). Coprire la vecchia password, il profilo errato e il file in uso esclusivo.
- Provare il certificato non attendibile con entrambi i metodi. Verificare [identità, metodo e privilegi](Tests/P0.04-bis/Credenziali.cs) durante la registrazione. Dopo un diniego rimuovere soltanto il diniego e riprovare lo stesso lotto.
- Usare esclusivamente risorse temporanee del runner per le prove negative. Riservare il [controllo con l’account di servizio](README.md#p105--rinnovo-e-verifica-con-laccount-di-servizio) alla verifica operativa della candidata P1.

### P1.06 – Collaudo integrato e chiusura di P1

La [candidata](Tests/P1.06/README.md#candidata) è il commit [`57f760b`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/57f760be0a2641a5d43ba9f14cda8cc570b55da9) di `main`. Il [verbale](Tests/P1.06/README.md) associa a questo commit la build, l’archivio verificato e le prove SQL Server 2022.

- [x] Gli interventi da P1.01 a P1.05, incluso P1.01-bis, hanno PR integrate, criteri verificati nel collaudo automatico e istruzioni operative aggiornate.
- [x] La [build Windows](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50521108488) e il [collaudo SQL Server 2022](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50654187812) hanno superato le regressioni P0 e le nuove prove. Sono documentati [689 esiti conformi](Tests/P1.06/README.md#risultati), inclusi 161 scenari SQL per modalità.
- [x] Il responsabile del progetto ha confermato il successo del [collaudo operativo](Tests/P1.06/Riscontro-operativo.md). La conferma è complessiva. Le misure pubblicate sono quelle del runner GitHub.
- [x] Il verbale distingue anomalie risolte, limiti residui e [decisione di consolidare `v1.1.0-alpha.7`](Tests/P1.06/README.md#decisione-di-chiusura).

### Confini della fase

P1 mantiene .NET Framework 4.8, `System.Data.SqlClient` e la pubblicazione transazionale dello snapshot. Le prove di affidabilità usano i workflow esistenti.

- **P2 · Evoluzione architetturale.** Separazione delle fasi ETL, staging, riprogettazione del logging e del registro, riconciliazione estesa e ulteriori tipizzazioni.
- **P3 · Modernizzazione tecnologica.** Scelta del framework di destinazione, progetto SDK-style, `Microsoft.Data.SqlClient` e revisione dell’automazione CI.
