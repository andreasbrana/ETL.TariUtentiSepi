# P0.04-bis – Collaudo di integrazione automatizzato su SQL Server 2022

**Fase 1 · Prerequisito P0.04 · Estensioni P0.05, P0.05-bis, P0.06, P0.07, P0.08, P0.09, P0.09-bis, P1.01, P1.01-bis, P1.02, P1.03, P1.04, P1.05, P2.02, P2.03 e P2.04**

Il collaudo esegue il binario Release di `ETL.TariUtentiSepi` con il parser e le transazioni reali. Confronta il codice restituito a Windows, la diagnostica e i dati persistiti. Ogni prova negativa verifica la causa prevista e lo stato delle tabelle, inclusi i casi in cui il server ha già confermato la transazione.

Il [verbale P1.06](../P1.06/README.md) riporta gli esiti per modalità e le misure della candidata P1. I tempi pubblicati nella sezione P1.01 si riferiscono al collaudo originario di quell’intervento.

## Esito iniziale P0.04-bis

[GitHub Actions, esecuzione n. 3](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50358993326) ha superato **24 prove su 24** sul [commit `9c5998b`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/9c5998b0a016557ffc9c8a6c3230dc5f9d0a9b30) con SQL Server 2022 Express 16.0.1000.6, compatibilità 160. In entrambe le modalità i due errori forzati hanno lasciato invariate le tabelle e il nuovo tentativo è riuscito. Dopo la verifica è stato rimosso l'avvio temporaneo sul push del ramo di sviluppo.

## Avvio e lettura dei risultati

1. In GitHub aprire **Actions → Integration Tests – SQL Server 2022 → Run workflow** e scegliere il ramo da verificare.
2. Avviare il workflow senza fornire parametri, credenziali o file.
3. Consultare **Summary** per gli scenari superati. Il job mostra anche versione del motore, script DDL eseguiti e ultima prova avviata. In caso di errore il collaudo si interrompe e il job fallisce.

Il [workflow](../../.github/workflows/integration-sql2022.yml) è separato dalla compilazione ordinaria. GitHub rende disponibile l'avvio manuale quando il file del workflow è presente sul ramo predefinito.

## Criteri di accettazione

I 12 scenari iniziali, i 10 di P0.05, i 9 di P0.05-bis, gli 8 di P0.06, i 2 di P0.07, i 15 di P0.08, i 17 di P0.09, i 13 di P0.09-bis, i 15 di P1.01, i 4 di P1.01-bis, i 5 di P1.02, i 21 di P1.03, i 16 di P1.04, i 14 di P1.05, gli 8 di P2.02, i 16 di P2.03 e i 17 di P2.04 si eseguono sia con `-a` sia con `-a -p`. Sono richiesti **404 esiti conformi**. Ogni processo esterno ha 60 secondi per terminare. Il collaudo controlla l'indicatore di lancio, il messaggio atteso nel log e un unico esito finale coerente per processo in console e nel log.

| Prova | Codice ETL | Riscontro SQL |
|---|---:|---|
| Prima acquisizione | 0 | Quattro utenti e primo lotto con cardinalità 4 |
| Nuovo snapshot al limite di riduzione del 25% | 0 | Tre utenti nuovi, secondo lotto con cardinalità 3 |
| Stesso lotto con contenuto diverso | 0 | Nessuna modifica |
| Cartella senza file | 1 | Nessuna modifica |
| File vuoto | 1 | Nessuna modifica |
| Sola intestazione | 1 | Nessuna modifica |
| Riga errata dopo una valida | 1 | Nessuna acquisizione parziale |
| Riduzione da tre a due utenti | 1 | Soglia superata, nessuna modifica |
| Esecuzione di `GiaAcquisito` negata | 1 | Errore SQL 229, nessuna modifica |
| Duplicato con indice univoco di prova | 1 | Fallimento di `InserisciUtenze` dopo la cancellazione e ripristino dello snapshot |
| Esecuzione di `RegistraLotto` negata | 1 | Fallimento dopo la copia e ripristino dello snapshot |
| Nuovo tentativo dello stesso lotto dopo il ripristino dei permessi | 0 | Tre utenti del terzo lotto e una sola registrazione aggiuntiva |

Per il lotto già acquisito e per ogni errore precedente al commit, la suite confronta tutte le colonne delle righe di `UTENTI` e `UTENTI_AGGIORNAMENTI` prima e dopo l'esecuzione, inclusi ID, valori nulli e date. Per le acquisizioni verifica codici soggetto, testo Windows-1252 con accenti e apostrofi, valori tipizzati di NCF, superficie e date di occupazione, numero di utenti e registrazione del lotto con cardinalità e data.

## P0.05 – Gestione della concorrenza e riconciliazione post-caricamento

Le [prove aggiuntive](ConcorrenzaERiconciliazione.cs) iniziano con tre lotti registrati e tre utenti pubblicati. Ogni anomalia deve produrre la diagnostica prevista e lasciare inalterate entrambe le tabelle.

| Prova | Codice ETL | Riscontro |
|---|---:|---|
| Lotto storico già acquisito | 0 | Nessuna modifica |
| Lotto inedito precedente allo snapshot | 1 | Lo snapshot più recente resta disponibile |
| Blocco esclusivo trattenuto dalla sessione di controllo | 1 | Timeout del blocco prima della cancellazione |
| Riga aggiunta dopo la cancellazione | 1 | Quattro righe SQL contro tre validate, rollback |
| Registrazione ignorata | 1 | Riga del lotto mancante, rollback |
| Cardinalità alterata nel registro | 1 | Valore 99 invece di 3, rollback |
| Riga di `UTENTI` eliminata durante la registrazione | 1 | Due righe SQL contro tre validate, rollback |
| Riprova dopo la rimozione delle anomalie | 0 | Un solo nuovo lotto con tre righe riconciliate |
| Due processi sullo stesso lotto | 0 e 0 | Un solo caricamento, un duplicato e un'unica nuova registrazione |
| Due processi su date diverse | 0 e 1 oppure 0 e 0 | Prevale lo snapshot più recente, con 10.001 righe distribuite in due batch di `InserisciUtenze` |

Le quattro anomalie di riconciliazione sono provocate da trigger temporanei nel database di prova, con la soglia percentuale disattivata. Il collaudo ripristina la configurazione prima del nuovo tentativo.

Per le due prove concorrenti la sessione amministrativa trattiene il blocco applicativo. Prima di rilasciarlo verifica in `sys.dm_tran_locks` che **due sessioni distinte** attendano il blocco esclusivo della transazione. I processi condividono il file di log. Si controllano entrambi i codici di uscita, i due esiti in console e nel log comune, il contenuto finale e il numero di lotti registrati. Se la data precedente ottiene il blocco per prima, entrambi i caricamenti possono riuscire in ordine cronologico. Nell'ordine inverso il lotto più vecchio deve fallire.

## P0.05-bis – Esito del commit

Le [prove sul commit](EsitoCommit.cs) usano un secondo database temporaneo per ogni modalità. Nelle prove di guasto viene eseguito `Program.Esegue` dell'assembly Release. Il collaudo sostituisce solo l'invio del commit con un comando SQL controllabile e verifica il codice restituito a `Main`. Le altre prove lanciano il processo Windows. Il binario distribuito non espone opzioni di simulazione.

| Prova | Codice ETL | Riscontro |
|---|---:|---|
| Registro senza la nuova colonna | 1 | Snapshot e storico invariati |
| Migrazione eseguita due volte e duplicato storico | 0 | Data e cardinalità conservate, identificativo storico nullo |
| Sessione interrotta prima del commit | 1 | Lotto assente, tabelle invariate, ripetizione ammessa |
| Rilancio del lotto assente | 0 | Una sola pubblicazione |
| Sessione interrotta dopo il commit | 1 | La nuova sessione ritrova lo stesso GUID e tre righe riconciliate |
| Rilancio del lotto confermato | 0 | Duplicato senza modifiche alle tabelle di pubblicazione |
| Login temporaneo disabilitato dopo il commit | 1 | Esito incerto con dati persistiti |
| Stesso lotto e cardinalità con GUID diverso | 1 | Nessuna conferma attribuita al tentativo errato |
| Divergenza fra registro e righe correnti | 1 | Esito incerto e nessuna nuova scrittura |

Nelle due prove di disconnessione, la sessione amministrativa identifica la richiesta del login di prova sul database isolato e attende che raggiunga `WAITFOR` immediatamente prima o dopo `COMMIT TRANSACTION`. Interrompe quella sessione con `KILL` mentre il comando è ancora in corso. Il server esegue il commit reale solo nel secondo caso. La prova riproduce i due stati persistenti possibili senza dipendere dai tempi di rete.

Negli ultimi tre casi il collaudo predispone lo stato SQL e simula l'errore del client. Per ciascun guasto verifica una sola chiamata di conferma, il messaggio specifico e l'assenza di falsi successi e credenziali nel log e in console.

## P0.06 – Credenziali e privilegi SQL

Le [prove di sicurezza](Sicurezza.cs) verificano entrambi i metodi di autenticazione. Le importazioni di P0.06 usano il login SQL temporaneo. La prova in lettura usa l’identità Windows amministrativa del runner. [P1.05](#p105--credenziali-e-privilegi-sql-server) aggiunge il caricamento completo con un account Windows standard.

| Prova | Riscontro |
|---|---|
| File DPAPI assente | Codice 1 e tabelle invariate |
| File DPAPI corrotto | Codice 1 senza ripiego su Windows |
| Connessione Windows | Il server conferma l'autenticazione integrata |
| Login SQL | Verifica del ruolo ETL e dei privilegi effettivi sullo schema e sulle tabelle |
| Cancellazione diretta | Errore SQL 229 |
| Preparazione senza transazione | Errore SQL 51003 |
| Preparazione senza blocco esclusivo | Errore SQL 51004 |
| Permesso di esecuzione revocato temporaneamente | Codice 1 con errore SQL 229, nessuna modifica |

Il workflow esegue due volte lo script delle procedure e del ruolo. Fra le esecuzioni riproduce le concessioni di alpha.7 e verifica infine che resti solo `EXECUTE` sullo schema. Il segreto di prova contiene anche separatori e caratteri non ASCII. La [build Windows](../../.github/workflows/build-net48.yml) verifica separatamente lo [script PowerShell di protezione](VerificaProtezione.ps1) con DPAPI e il rifiuto di sovrascrivere un file esistente.

## P0.07 – Logging e tracciabilità delle esecuzioni

Le [prove di tracciabilità](Tracciabilita.cs) aggiungono due scenari per modalità sullo stesso file di log del primo caricamento.

| Prova | Riscontro |
|---|---|
| Rilancio del primo lotto | Codice 0, nuovo GUID, quattro contatori a zero, log precedente conservato e tabelle invariate |
| Due righe valide, una riga bianca e una non valida | Codice 1, categoria `Validazione`, tre righe lette, due validate, nessuna pubblicata e una scartata. Il nome file libero compare solo come impronta. Le tabelle restano invariate. |

Le prove esistenti confrontano il GUID di console e log con `id_esecuzione` per ogni pubblicazione. Nelle prove concorrenti separano i log per GUID e verificano l'attribuzione delle righe, anche con due processi sullo stesso lotto. Il riepilogo distingue rollback, commit confermato dopo la riconnessione e risultato incerto. Il collaudo verifica anche che la diagnostica escluda valori sintetici riservati, login, password e percorsi locali.

## P0.08 – Consegna e integrità del CSV

Le [prove di consegna](ConsegnaCsv.cs) utilizzano un terzo database temporaneo per ogni modalità di avvio. Le prove precedenti usano un [generatore di lotti sintetici](../FlussoSintetico.cs) indipendente dal codice applicativo.

| Scenari | Riscontro |
|---|---|
| Primo lotto di 100 record | Pubblicazione con manifest e soglia del 10% |
| Manifest obbligatorio assente o riferito a un'altra data | Codice 1 anche in presenza di un CSV precedente valido |
| 95 righe su 100, conteggio errato a SHA-256 coerente, contenuto alterato a dimensione invariata | Tre rifiuti prima dell'avvio della scrittura |
| Riprova con lo script del produttore e rilancio senza manifest | Pubblicazione del lotto corretto, protezione del manifest dalla sovrascrittura, duplicato senza modifiche |
| Modalità transitoria con manifest malformato o bloccato, scrittore attivo o CSV recente | Quattro rifiuti con tabelle invariate |
| Modalità transitoria senza manifest, riduzione con soglia 0 | Blocco per cardinalità, anche se il CSV è stabile |
| CSV stabile e successivo lotto con manifest | Avviso di garanzie ridotte nel primo caso. Verifica del manifest nel secondo |

Per ogni rifiuto si confrontano interamente le due tabelle e si verifica il codice 1. Il test di stabilità usa tempi di modifica controllati. Lo script PowerShell riceve il conteggio previsto dallo scenario e opera esclusivamente su dati sintetici.

## P0.09 – Vincoli di UTENTI

Le [prove SQL dirette](TipiUtenze.cs) usano la connessione amministrativa del database effimero e verificano i vincoli indipendentemente dal parser.

| Prova | Risultato atteso |
|---|---|
| Valori facoltativi assenti, numeri ai limiti positivi, date coincidenti o successive | Inserimenti ammessi e annullati al termine della prova |
| NCF e superficie uguali a zero o negativi | Errore SQL 547 per ciascun inserimento |
| Data iniziale assente o data finale precedente | Errore SQL 515 per l'inizio assente e 547 per l'intervallo invertito |

Altre quattordici prove usano un database effimero con le quattro colonne testuali di `alpha.4`.

| Prove | Risultato atteso |
|---|---|
| ETL con vecchio schema e migrazione con tabella popolata | Codice ETL 1 ed errore SQL 51006, schema e dati invariati |
| Struttura inattesa su tabella vuota | Errore SQL 51007 |
| Doppia migrazione a tabella vuota e prima acquisizione | Registro conservato, date e numeri tipizzati, zeri convertiti in `NULL` |
| Inizio assente, fine precedente, NCF eccessivo, migliaia irregolari, superficie con tre decimali | Cinque lotti rifiutati alla seconda riga dati con codice 1, entrambe le tabelle invariate |
| Tipi degli identificativi catastali dopo la migrazione | Foglio, Numero e Subalterno rimangono `nvarchar(8) NULL` |
| Foglio di nove unità UTF-16 dopo la normalizzazione | Lotto rifiutato alla seconda riga dati con codice 1, entrambe le tabelle invariate |
| Tipo della fonte di aggiornamento NCF dopo la migrazione | `fonte_aggiornamento_ncf` rimane `nvarchar(32) NULL` |
| Fonte di 33 unità UTF-16 dopo la normalizzazione | Rifiuto alla seconda riga dati con codice 1, tabelle invariate e valore assente dalla diagnostica |

Nelle prove di caricamento la suite rilegge i tre identificativi da SQL Server e confronta i valori con le stringhe attese, compresi gli spazi interni e le barre. Verifica anche i `NULL` per soli zeri, soli spazi e campo vuoto.

Per la fonte NCF si controllano la presenza di `NULL` con NCF positivo, la conservazione della descrizione con NCF nullo, gli spazi interni multipli, la conversione in `NULL` dei valori di soli zeri e il caricamento al limite di 32 unità UTF-16.

Solo la preparazione del collaudo rimuove la riga sintetica prima delle prove a tabella vuota.

## P0.09-bis – Migrazione con UTENTI popolata

Le [13 prove](MigrazioneUtenze.cs) usano un database effimero distinto. Il collaudo legge [lo stesso script del DBA](../../Database/Migrazioni/P0.09-bis.sql) e cambia il valore di `@applica` in memoria solo per la modalità di conversione.

| Prove | Risultato atteso |
|---|---|
| Schema già tipizzato o inatteso, tabella vuota | La conversione si ferma prima della scrittura. |
| Lettura con soli permessi `SELECT`, registro senza cardinalità o discordante, più errori sulla stessa riga, due lotti con lo stesso orario | Un solo riepilogo aggregato, conteggio per riga e per campo, blocco delle conversioni incompatibili. |
| Una superficie con tre decimali dopo una diagnosi favorevole | Nessun arrotondamento e nessuna modifica alle altre righe. |
| Blocco ETL detenuto da un'altra sessione e trigger DML attivo | Rifiuto della conversione senza disabilitare protezioni. |
| Errore forzato da un trigger DDL dopo due cambi di tipo | Rollback dello schema e dei valori, registro invariato, nessuna transazione aperta. |
| Conversione di 14 righe con ID non contigui, seguita da un secondo tentativo | Riscontro dei quattro valori per ID, inclusi `,5` e `,50`, confronto delle altre colonne e di tutto il registro. Rifiuto della seconda conversione. |
| Rilancio dell'ultimo lotto e arrivo di un nuovo CSV | Il primo lascia lo snapshot intatto. Il secondo aggiorna gli utenti e aggiunge esattamente una registrazione. |

## P1.01 – Timeout e volumi

Le [prove sui timeout](TimeoutSql.cs) usano due database dedicati per modalità di lancio. Il primo isola i guasti, il secondo misura le sostituzioni con l'INI precedente. Il caso del blocco applicativo già incluso in [P0.05](ConcorrenzaERiconciliazione.cs) verifica anche il limite di 10 s e l'assenza di preparazione.

| Prove per modalità | Stimolo | Riscontro |
|---:|---|---|
| 3 | Limite nullo, poi 1 e 3600 s in entrambi gli ordini | Il primo avvio fallisce prima del log. Gli altri due pubblicano una volta ciascuno. |
| 1 | Un listener sul solo loopback della VM lascia senza risposta la negoziazione iniziale | Scadenza della connessione a 15 s, codice `1`. L'istanza SQL resta su memoria condivisa. |
| 3 | Blocco condiviso di tabella incompatibile con la cancellazione, rilancio e duplicato | Staging completato, preparazione interrotta a 2 s prima della copia finale. Dopo il rollback, una sola pubblicazione. |
| 1 | Risposta persa dopo il commit e blocco esclusivo della tabella durante la rilettura | Il punto di ingresso con la conferma simulata di P0.05-bis restituisce `1` e `caricate=incerto` alla scadenza dei 15 s. Un solo commit e GUID confermato dal controllo esterno. |
| 3 | Un trigger attende 25 s sulla sola riga 10.001 del secondo batch, poi rilancio e duplicato | Scadenza della copia a 4 s, rollback anche delle prime 10.000 righe. Un solo lotto dopo il rilancio. |
| 4 | Due caricamenti per ciascuno dei due volumi | Verifica dello snapshot e del registro. La seconda esecuzione di ciascuna coppia sostituisce uno snapshot della stessa dimensione. |

Per ogni scadenza controllare operazione, limite, durata e GUID. La durata rilevata dal provider può anticipare il limite di prova al massimo di 500 ms per la granularità del timer. La prova completa deve terminare entro il limite più 10 s, includendo avvio, gestione dell'errore e controlli. Un processo terminato forzatamente dal collaudo dopo 60 s causa sempre un fallimento. Dopo i timeout di caricamento si confrontano entrambe le tabelle, si verifica che la sessione ETL sia chiusa e si riacquisisce il blocco da una sessione indipendente.

### Misure sintetiche

[GitHub Actions, SQL Server 2022 Express](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50460837133) ha misurato i tempi in millisecondi sulla VM Windows Server 2022 con SQL locale. Il [generatore](../FlussoSintetico.cs) usa campi fittizi per ottenere circa 220 byte per riga in Windows-1252. Il primo lotto da 66.820 righe (14.700.959 byte) approssima il volume dei flussi di riferimento. Il secondo da 100.000 righe (22.000.559 byte) simula un carico superiore di circa il 50%. Ogni cella riporta una misura singola della sostituzione a parità di volume.

| Righe | Avvio | Preparazione (ms) | Copia (ms) | Intera esecuzione (ms) |
|---:|---|---:|---:|---:|
| 66.820 | `-a` | 1060 | 1453 | 3543 |
| 66.820 | `-a -p` | 1029 | 1404 | 3492 |
| 100.000 | `-a` | 863 | 1677 | 4051 |
| 100.000 | `-a -p` | 832 | 1646 | 3999 |

I [limiti iniziali](../../README.md#124-timeout-sql-p101) di 60 e 120 s sono rispettivamente circa 57 e 72 volte i massimi osservati per preparazione e copia. Il margine maggiore per la copia tiene conto del trasferimento su rete e della variabilità dei dati e dei tempi di risposta del server. Le durate osservate possono variare anche a parità di righe. Per la taratura definitiva servono più lanci nella finestra notturna, con volumi e carico rappresentativi. La durata massima dello scheduler resta da confermare.

## P1.01-bis – Formato delle date di occupazione

Per ciascuna modalità, [quattro prove](TipiUtenze.cs) usano lo stesso identificativo di lotto. Le prime tre introducono sulla seconda riga, a turno, una data iniziale con barre, una data finale con barre e una fine impossibile (`31-04-2024`). Si verificano codice `1`, diagnostica del campo, contatori, snapshot e registro invariati. La quarta prova ripresenta il CSV corretto con date `gg-MM-aaaa` e verifica i dati pubblicati. Il collaudo della migrazione P0.09-bis conserva le date storiche con barre.

## P1.02 – Errori concatenati e recupero

I [cinque scenari](Recupero.cs) usano un database effimero distinto per ogni modalità. Le interruzioni riguardano solo la sessione del login ETL di prova, dopo averne osservato l’attesa nel database temporaneo.

| Scenario | Esito atteso |
|---|---|
| Pubblicazione iniziale | Codice `0`, tre righe e un lotto di riferimento. |
| Interruzione durante l’inserimento nel registro | Codice `1`, errore di registro seguito da rollback non confermato, `caricate=incerto` e `recupero=Verificare`. La sessione indipendente controlla entrambe le tabelle e il rilascio del blocco. |
| Log indisponibile alla prima scrittura dopo il commit | Codice `1`. Lo standard error conserva GUID, lotto, tre righe pubblicate e `recupero=NonRipetere`. Il GUID corrisponde al registro. |
| Ripresentazione dello stesso lotto dopo il ripristino del log | Codice `0`, nessuna nuova registrazione o modifica allo snapshot. |
| Risposta al commit persa e disconnessione della nuova sessione in attesa del blocco | Un solo tentativo di commit. Codice `1`, `caricate=incerto` e `recupero=Verificare`. La sessione indipendente verifica la pubblicazione e il GUID. |

## P1.03 – Validazione del CSV e consegna SEPi

Le [21 prove per modalità di lancio](TracciatoSepi.cs) verificano la [matrice dei controlli](../../README.md#p103--controlli-sulla-consegna) su un database temporaneo.

- Due prove pubblicano un riferimento di 100 record e verificano che un nome temporaneo isolato non sia selezionato.
- Sei anomalie vengono ripetute con e senza manifest. Sono una colonna mancante, una aggiuntiva, una riga parziale, un BOM incompatibile, byte Windows-1252 non validi in UTF-8 e un carattere UTF-8 incompleto. Il manifest corrisponde ai byte inviati. Ciascun errore deve bloccare la scrittura e lasciare intatte entrambe le tabelle.
- Quattro prove coprono la ripresa del trasferimento e l’arrivo del manifest durante l’attesa del blocco SQL, il rilancio con riscontro errato e quello con riscontro corretto. Per variare il file si attende che SQL Server mostri il processo in coda. La prova positiva confronta anche il testo letterale memorizzato in `UTENTI`.
- Tre prove mostrano il limite di `solo_csv`. Con una soglia del 10%, il file da 95 righe su 100 viene respinto con il manifest originario. Senza riscontro lo stesso file stabile viene pubblicato con un solo avviso prima della scrittura. Il manifest sopraggiunto dopo il commit non modifica il lotto già registrato.

## P1.04 – Concorrenza e ripresa dopo un’interruzione

Le [prove di ripresa](Ripresa.cs) avviano due processi reali su un database temporaneo dedicato a ciascun caso. Si parte da un lotto di tre righe. La sessione amministrativa trattiene un blocco condiviso su `UTENTI` finché il primo processo ha il blocco di pubblicazione e il secondo è in coda. Al rilascio del blocco condiviso inizia la copia. Un trigger di prova ferma il primo processo alla riga 10.001, dopo un batch da 10.000 righe nella stessa transazione. Il collaudo ricontrolla in `sys.dm_exec_requests` e `sys.dm_tran_locks` che il primo processo attenda il blocco del collaudo e che il secondo attenda il blocco di pubblicazione del primo. Solo allora interrompe la sessione SQL del primo processo, subito oppure dopo la scadenza dell’attesa del secondo.

| Consegna al secondo processo | Interruzione entro il limite | Interruzione dopo il timeout di 10 s |
|---|---|---|
| Stesso CSV e stesso manifest | Il secondo pubblica il lotto una sola volta. | Entrambe le tabelle restano invariate. Il rilancio pubblica quel lotto una sola volta. |
| Lotto successivo con codici soggetto diversi | Il secondo pubblica tutte e sole le righe più recenti. | Entrambe le tabelle restano invariate. Il rilancio pubblica il lotto successivo. |

Il primo termina con `1`, `origine=Caricamento`, `caricate=incerto` e `recupero=Verificare`. Il secondo termina con `0` se pubblica, altrimenti con `1`, `caricate=0` e `recupero=Riprovare`. La prova riacquisisce subito il blocco di pubblicazione, verifica l’assenza di sessioni ETL residue e, dopo un timeout, confronta le due tabelle prima del [rilancio controllato](../../README.md#p104--ripresa-dopo-uninterruzione-con-due-processi).

Per ciascuna modalità si contano 16 prove. Nei quattro casi si verificano il caricamento iniziale, la coppia concorrente e un duplicato senza modifiche alle tabelle di pubblicazione. Si aggiungono due rilanci dopo timeout e due tentativi di riproporre il primo lotto ormai superato. Il controllo finale comprende tutte le 10.001 righe e le due registrazioni attese, con i GUID delle esecuzioni che hanno pubblicato.

## P1.05 – Credenziali e privilegi SQL Server

Le [14 prove per modalità](Credenziali.cs) usano un database dedicato e un [account Windows locale temporaneo](ProfiloWindows.cs). Per il login SQL la password nuova è casuale e passa allo [script di protezione](../../Strumenti/Proteggi-PasswordSql.ps1) sullo standard input del processo. Il profilo viene caricato anche per i successivi avvii dell’ETL.

| Prove | Condizione | Riscontro |
|---:|---|---|
| 1 | Login SQL prima del rinnovo | Snapshot iniziale di tre righe |
| 4 | Rotazione della password e passaggio al nuovo profilo | Vecchio file rifiutato dal server, file nuovo indecifrabile dal runner e inaccessibile sotto blocco esclusivo. Lo stesso lotto passa con profilo e file corretti. |
| 3 | Certificato temporaneamente escluso dalle radici attendibili della VM | Rifiuto TLS con autenticazione SQL e integrata. Ripristinata la fiducia, il login SQL pubblica il lotto. |
| 2 | Diniego di `EXECUTE` su `RegistraLotto` al login SQL | Errore 229 dopo la copia, rollback e nuovo tentativo riuscito |
| 1 | Autenticazione Windows | Pubblicazione con l’account locale standard e verifica del metodo integrato |
| 3 | Diniego di `EXECUTE` sulla preparazione all’utente Windows | Errore 229, nuovo tentativo riuscito e duplicato senza modifiche alle tabelle di pubblicazione |

Prima di sospendere la fiducia nel certificato, il collaudo confronta l’impronta del file pubblico con quella prodotta da [InstallaSql.ps1](InstallaSql.ps1) e verifica la presenza della stessa radice. Il ripristino avviene in `finally`. Ogni tentativo usa un nuovo processo con verifica TLS attiva. La connessione amministrativa già aperta confronta tutte le colonne delle due tabelle dopo ciascun errore. L’esito atteso è `1`, `caricate=0` e `recupero=Correggere`, con la causa specifica. Log, standard output e standard error vengono controllati per escludere credenziali e percorsi protetti.

Un trigger temporaneo sul registro verifica `ORIGINAL_LOGIN()`, `CONNECTIONPROPERTY('auth_scheme')` e i [privilegi applicativi](Sicurezza.cs) sulla sessione che pubblica. Il collaudo rimuove i soli dinieghi introdotti per la prova. I permessi tornano disponibili attraverso il ruolo `etl_tari_caricamento`. Il [controllo sul profilo di servizio](../../README.md#p105--rinnovo-e-verifica-con-laccount-di-servizio) rimane separato.

## Isolamento

- Il runner GitHub `windows-2022` installa SQL Server 2022 Express dal pacchetto Microsoft verificato con SHA-256. L'istanza locale `SEPITEST` usa memoria condivisa, con TCP e named pipe disabilitati. Il certificato TLS temporaneo viene installato e reso attendibile esclusivamente sulla VM di collaudo.
- Il collaudo verifica il motore 16.x e imposta la compatibilità a 160 solo sul database appena creato. Esegue i tre [script DDL del repository](../../Database/DDL/) nell'ordine di installazione.
- Una connessione Windows prepara il database e verifica i risultati. L’ETL usa login temporanei dedicati, SQL e per P1.05 anche Windows. Nel database appartengono al solo ruolo applicativo `etl_tari_caricamento` oltre a `public`. I file delle password SQL usano DPAPI `CurrentUser`.
- Il programma genera CSV sintetici, file DPAPI, INI e log in una cartella temporanea. Al termine rimuove i file, i login, il database e l’account temporaneo di P1.05. Il workflow non pubblica artefatti e GitHub elimina la macchina virtuale.

La suite automatica usa un’istanza locale e dati sintetici. Il successo del collaudo operativo è stato confermato separatamente per la [Fase 1](../../ROADMAP.md#punto-di-partenza) e la [Fase 2](../P1.06/README.md#decisione-di-chiusura).

## P2.02 – Separazione delle fasi ETL

Si aggiungono otto casi per modalità. I controlli delle tabelle usano una sessione amministrativa separata. Il processo ETL può solo eseguire procedure sullo schema.

| Prove | Scenario | Riscontro |
|---:|---|---|
| 2 | [Accesso diretto](Sicurezza.cs) alle due tabelle | SQL 229 per ogni `SELECT`, `INSERT`, `UPDATE` e `DELETE` |
| 1 | [Copia e registrazione](Sicurezza.cs) fuori transazione o senza blocco | SQL 51003 e 51004 |
| 1 | [Parametro JSON di CaricaStaging](Sicurezza.cs) con oggetto, array vuoto o 10.001 righe | SQL 51011 prima dell’inserimento |
| 1 | [Esecuzione di `InserisciUtenze` negata](Program.cs) | SQL 229 dopo la preparazione, snapshot e registro invariati |
| 2 | [Installazione con modulo estraneo o ulteriore permesso](PubblicazioneSql.cs) | SQL 51012 e 51013. Verifica delle concessioni dopo il rollback e reinstallazione |
| 1 | [Confronto dei 30 valori](PubblicazioneSql.cs) | Corrispondenza tra CSV UTF-8 e SQL, inclusi virgolette, barra inversa, tabulazione, Unicode, spazi, zeri, valori tipizzati, testo vuoto e `NULL` |

Per le sostituzioni da 66.820 e 100.000 righe il processo di prova rileva anche `picco_bytes`, massimo osservato di `PeakWorkingSet64` con campionamento ogni 100 ms. È una misura del processo ETL e può escludere l’ultimo intervallo. [Confronto con P1](../../Documentazione/P2.02/README.md#misure-di-carico).

## P2.03 – Staging SQL

Le [16 prove aggiuntive per modalità](StagingSql.cs) usano un database effimero distinto. Il processo esegue il binario Release con il ruolo `etl_tari_caricamento`. Solo l’account amministrativo del runner cambia le procedure o i permessi per simulare guasti, ripristinando ogni definizione dopo la prova.

| Prove | Caso | Riscontro |
|---:|---|---|
| 1 | Schema della temporanea | Tipo, lunghezza, precisione, scala, nullabilità e collation dei 30 campi coincidono con `UTENTI`. |
| 1 | Snapshot iniziale | Tre righe e una registrazione con GUID. |
| 2 | Isolamento e preparazione | Un secondo collegamento con lo stesso login non vede la temporanea. La preparazione rifiuta staging assente o vuoto. Il rollback elimina la temporanea anche a connessione aperta. |
| 1 | Risposta del contratto P2.03 | Il nuovo binario si ferma all’apertura, prima della lettura. |
| 2 | Diniego di `EXECUTE` su `CaricaStaging` o `VerificaStaging` | SQL 229 prima della preparazione. |
| 5 | Riga mancante, salto, GUID o transazione estranei, progressivo duplicato | SQL 51015 o 2627, nessuna preparazione, snapshot e registro invariati. |
| 1 | Manifest tardivo | In `solo_csv` il file di controllo compare mentre l’ultima chiamata di staging attende un blocco di prova. Il ricontrollo impedisce la cancellazione. |
| 2 | Limite di copia | Una scadenza durante lo staging precede la preparazione. Due ritardi di 2 e 3 secondi esauriscono il limite complessivo di 4 secondi durante il trasferimento finale. |
| 1 | Rilancio dello stesso lotto con 20.001 righe | Il trigger osserva nell’ordine 10.000, 10.000 e 1 riga. La temporanea è assente alla registrazione. Il collaudo confronta le righe pubblicate con il flusso sintetico. |

Le prove di P1.01 e P1.04 continuano a interrompere la copia alla riga 10.001 su `UTENTI`. La verifica del commit su nuova sessione resta quella di P0.05-bis. Nei casi di errore prima della preparazione lo staging compare in `copia_ms` e manca `preparazione_ms`.

Nelle [misure di volume](TimeoutSql.cs) da 66.820 e 100.000 righe, `tempdb_bytes` è il massimo campionato delle pagine nette degli oggetti utente in `tempdb` per il login di prova. Il [monitoraggio amministrativo](DatabaseDiProva.cs) somma sessione e task attivi a intervalli di circa 100 ms. La misura può perdere picchi brevi ed esclude file di log e oggetti interni. Per il dimensionamento in esercizio considerare anche il carico delle altre sessioni.

## P2.04 – Registro delle esecuzioni

[RegistroEsecuzioni.cs](RegistroEsecuzioni.cs) usa un database isolato per ciascuna modalità. I controlli dei privilegi sono in [Sicurezza.cs](Sicurezza.cs). Le 17 prove aggiuntive per modalità portano il totale a 202 per `-a` e 202 per `-a -p`.

| Prove | Verifica |
|---:|---|
| 3 | Pubblicazione, duplicato con GUID distinto e riapplicazione del DDL senza perdita dello storico |
| 2 | Nessun lotto e CSV parzialmente validato con conteggi e righe scartate |
| 3 | Apertura negata, recupero di un tentativo assente e scadenza del comando dopo 5 secondi |
| 2 | Scrittura rifiutata prima della transazione e successivo recupero amministrativo |
| 2 | Tentativo conservato al rollback e processo interrotto mentre attende il blocco |
| 3 | Guasto dopo il commit, strumento PowerShell con anteprima e rifiuto dei conflitti, nuovo tentativo senza ripubblicazione |
| 2 | Operazioni dirette sul registro negate e recupero amministrativo precluso all’ETL |

Le prove di [commit](EsitoCommit.cs) e [log indisponibile](Recupero.cs) controllano anche la registrazione di un esito incerto, di un commit confermato dopo la riconnessione e di un guasto del log dopo il successo SQL. Lo strumento viene eseguito con l’identità amministrativa della VM, solo sui file sintetici creati dal test.
