# P2.01 · Transizione e collaudo

[Progetto architetturale](README.md) · [Comportamento di riferimento](Stato-attuale.md) · [Roadmap](../../ROADMAP.md)

## Riferimenti per il confronto

La [PR #23](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/23) chiude la progettazione di P2.01. Le [decisioni approvate](README.md#decisioni-approvate) fissano il perimetro del refactoring. Il responsabile ha poi autorizzato [P2.02](../P2.02/README.md) e richiesto il solo `EXECUTE` sullo schema.

| Riferimento | Verifica prevista |
|---|---|
| Versione applicativa [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/tree/v1.1.0-alpha.7) · `4e0bbe0` | Conservare CLI, INI, formato dei log, regole sui 30 campi, contratto SQL e comportamento di recupero. |
| Commit di merge della PR #23 su `main` | Punto di partenza del futuro ramo di lavoro. Verificare che rispetto al tag siano cambiati soltanto i cinque documenti Markdown della PR. Se `main` è avanzato, controllare le differenze prima del refactoring. |
| [Verbale P1.06](../../Tests/P1.06/README.md#risultati) e [matrice degli esiti](Stato-attuale.md#esito-e-recupero) | Confrontare separatamente 230 prove del parser, 137 degli esiti e 161 scenari SQL per ciascuna modalità. Tenere separata la verifica DPAPI. |
| [Pacchetto Windows della versione di riferimento](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50656999367) | Verificare il commit in `SOURCE.txt` e confrontare l’impronta dell’eseguibile con il [verbale](../../Tests/P1.06/README.md#candidata). L’archivio GitHub ha una conservazione limitata. |

## Percorso per P2.02

Si propone di spostare una responsabilità alla volta. Ogni passo deve lasciare una versione eseguibile e verificabile con gli stessi CSV sintetici. Il primo obiettivo è poter provare una trasformazione senza costruire un database e simulare un errore SQL senza dover leggere un CSV reale.

| Passo | Cosa cambia | Prova di uscita |
|---|---|---|
| 1. Fissare il comportamento | Rilevare ordine delle chiamate, campi, conteggi, categorie e recupero dei casi di riferimento. Rendere esplicito il punto di osservazione dei valori trasformati. | Stessi risultati prima e dopo la sostituzione dell’accesso per riflessione a `_tabellaDati`. |
| 2. Estrarre le regole | Spostare tracciato, conversioni, regola di riduzione e valutazione delle evidenze in componenti indipendenti. Lasciare `Utenze` come delegante temporaneo. | Con lettore in memoria verificare i 30 campi, i valori limite e una riga errata dopo una valida. Nessuna dipendenza da `SqlClient`. |
| 3. Isolare la sorgente | Spostare scansione da `Aggiornamenti` e lettura fisica da `Utenze`. Associare il ricontrollo finale al lotto validato. | Un duplicato noto non apre il file. Un errore all’ultimo byte non raggiunge la pubblicazione. Un manifest tardivo sotto blocco impedisce la preparazione. |
| 4. Isolare la pubblicazione | Spostare insieme blocco, controlli, preparazione, copia, registro, commit e rollback. Separare la sessione di verifica. Conservare il punto di simulazione del commit. | Con due processi verificare ordine dei lotti, una sola pubblicazione, rilascio del blocco e nessun nuovo invio dopo una risposta persa. |
| 5. Comporre e semplificare | Spostare la creazione di `Esecuzione` da `Log` al punto di ingresso. Collegare i nuovi contratti al coordinatore e rimuovere i deleganti quando non usati. | Un solo GUID per tentativo, errore principale conservato, riepilogo coerente dopo il rilascio. Nessuna firma del coordinatore espone `SqlConnection` o `SqlTransaction`. |

**Aggiornamento del piano.** Il requisito `EXECUTE` rende necessario aggiornare le procedure e il ruolo insieme al binario. Il ritorno al solo eseguibile di alpha.7 è incompatibile con i nuovi privilegi. Seguire le [istruzioni di installazione e recupero](../../Database/README.md#77-privilegi-di-esecuzione-p202). I riferimenti seguenti alle prove e alle alternative di staging partono dalla configurazione storica di P1. Ogni opzione successiva deve rispettare il vincolo di P2.02.

## Proteggere le prove esistenti

Il [verbale di P1](../../Tests/P1.06/README.md#risultati) documenta 689 prove superate sulla candidata di P1. È il riferimento storico per i confronti. In P2 contano le asserzioni e gli scenari coperti, oltre al numero di prove.

| Suite | Vincolo da gestire | Come controllare la transizione |
|---|---|---|
| [Parser e cardinalità](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.03/VerificaP003.csproj) · 230 | Compila direttamente dieci sorgenti dell’applicazione. [Il test](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.03/Program.cs#L38-L95) istanzia `Utenze` con database nullo e legge un campo privato. | Aggiornare le inclusioni esplicite nel progetto e nei test. Confrontare i valori sul risultato in sola lettura e mantenere il rifiuto di dati parziali o riutilizzati. |
| [Esiti](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.04/Program.cs) · 137 | `Scenario` implementa insieme `IDatabase` e `IUtenze`. Le prove usano le funzioni di creazione di `Program.Esegue`. | Separare i sostituti di sorgente e pubblicatore. Verificare anche la mancata chiamata all’operazione successiva in caso di guasto. |
| [Integrazione SQL](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.04-bis/README.md) · 161 per modalità | Il collaudo usa il processo reale e, per la [risposta persa](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.04-bis/EsitoCommit.cs#L128-L151), un delegato di conferma. | Conservare l’iniezione del guasto prima e dopo la conferma reale. Ispezionare entrambe le tabelle da un’altra sessione con `-a` e `-a -p`. |

Le ultime due suite fanno riferimento al progetto e usano [InternalsVisibleTo](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Properties/AssemblyInfo.cs#L21-L22). Evitare di rendere pubblici i componenti per collaudarli.

### Criteri di accettazione per il refactoring

- La [build Windows](../../.github/workflows/build-net48.yml) esegue parser, esiti e verifica DPAPI. Il [workflow SQL Server 2022](../../.github/workflows/integration-sql2022.yml) si avvia manualmente. Registrare le due esecuzioni sul codice candidato prima di chiudere P2.02.
- Ripetere [consegna tardiva](../../Tests/P0.04-bis/TracciatoSepi.cs), [interruzione nel secondo batch](../../Tests/P0.04-bis/Ripresa.cs), [rollback incerto e guasti successivi](../../Tests/P0.04-bis/Recupero.cs), [riservatezza](../../Tests/P0.04-bis/Tracciabilita.cs) e [privilegi effettivi](../../Tests/P0.04-bis/Credenziali.cs). Usare database isolati e dati sintetici.
- Confrontare conteggi, contenuto, molteplicità, stato del registro, categorie, codici e recupero. GUID e tempi varieranno fra esecuzioni. Controllare la coerenza del GUID all’interno di ogni tentativo.
- Confrontare con P1 su 66.820 e 100.000 righe sintetiche, a parità di ambiente. Registrare durata, memoria massima del processo e attesa del blocco. Le [misure GitHub di P1](../../Tests/P1.06/README.md#tempi-della-candidata) non fissano una soglia di produzione. Il limite dello scheduler e i tempi di rete restano da rilevare.
- Fermare la transizione se un contratto P1 cambia senza decisione esplicita. Per ogni prova adattata mantenere la corrispondenza fra comportamento precedente e nuova asserzione.

## Decisioni successive

Queste ipotesi servono a verificare che i confini di P2.02 consentano le evoluzioni successive. Ciascun intervento dovrà documentare costi, prova di guasto e strategia di ritorno prima di entrare in esercizio.

### P2.03 · Staging SQL

La prima ipotesi da collaudare è una **tabella temporanea locale alla sessione di pubblicazione**. Il pubblicatore la crea nella medesima connessione fisica, dopo il blocco e i controlli di ammissibilità. Carica i valori tipizzati con un progressivo tecnico, verifica il conteggio e ricontrolla la consegna prima di preparare `UTENTI`. Trasferisce le righe nella destinazione e riconcilia registro e snapshot nella stessa transazione. La sessione di diagnosi deve continuare a funzionare anche quando la tabella temporanea non esiste più.

| Strategia | Beneficio | Rischio da verificare |
|---|---|---|
| Copia diretta attuale | Percorso più breve, già collaudato. Riferimento per il confronto e per il ripristino. | Nessun confronto SQL intermedio prima della sostituzione. |
| Temporanea locale | Isolamento dei tentativi e rilascio alla chiusura della sessione. | Maggior uso di `tempdb`, doppio trasferimento dei dati in SQL e possibile aumento della durata del blocco. Verificare tipi, collation, autorizzazioni e tempi. |
| Persistente per GUID | Può supportare analisi successive o ripresa da dati conservati. | Richiede regole per accessi, conservazione dei dati personali, cancellazione e lotti orfani. Non offre da sola una ripresa sicura. |

**Prova discriminante.** Un solo `INSERT … SELECT` cambia i gruppi di righe osservati dai trigger. [Ripresa](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.04-bis/Ripresa.cs#L30-L44) e [TimeoutSql](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Tests/P0.04-bis/TimeoutSql.cs#L119-L138) isolano la riga 10.001 nel secondo batch su `UTENTI`. Provare gruppi deterministici di 10.000 per progressivo, mantenere vincoli e trigger e verificare tempi finiti anche sul trasferimento finale. Non azzerare il limite di tempo a ogni gruppo. Se falliscono equivalenza, protezione dei dati o verifiche di carico, mantenere la copia diretta e rivedere il progetto.

### P2.04 · Registro delle esecuzioni

Separare il tentativo (GUID, modalità, avvio, lotto eventuale, fase, conteggi, evidenza, recupero e fine) dalla pubblicazione (una riga per lotto in `UTENTI_AGGIORNAMENTI`). Un tentativo interrotto può restare senza conclusione. Non dedurre un rollback da questa assenza e non usare il nuovo registro per decidere i duplicati.

Valutare un giornale tecnico locale per conservare l’assenza di scritture SQL sui duplicati e coprire i guasti di connessione. Un registro SQL separato agevolerebbe la consultazione fra host, ma richiederebbe permessi, una politica per i guasti prima della connessione e una decisione esplicita sulle scritture accessorie. Una registrazione nella transazione di pubblicazione si perderebbe al rollback. Prima della scelta definire conservazione, accessi e comportamento in caso di indisponibilità.

### P2.05 · Logging strutturato

Usare lo stesso GUID e gli eventi del coordinatore. Confrontare un formato strutturato per riga con l’estensione dei campi testuali esistenti. Distinguere il riepilogo per tentativo dagli eventi di dettaglio. Provare due scrittori, log indisponibile e guasto dopo il commit. Mantenere leggibili i segnali attesi dallo scheduler. Escludere righe CSV, percorsi liberi, credenziali, stringhe di connessione e messaggi grezzi del provider.

### P2.06 · Riconciliazione estesa

Confrontare le righe trasformate con lo staging e lo staging con la destinazione anche dopo la registrazione. Preservare le ripetizioni, senza assumere una chiave naturale o usare `id`. Il semplice conteggio o un confronto di insiemi distinti non rileva tutti gli scambi. Provare due copie di A e una di B contro una di A e due di B, oltre a `NULL`, stringa vuota, spazi finali e variazioni di maiuscole. La collation attuale può considerare uguali testi differenti. Valutare il confronto esatto dei valori tipizzati con molteplicità e misurarne il costo prima di scegliere l’algoritmo.

### P2.07 · Tipizzazione progressiva

Per ogni campo confrontare conservazione testuale, colonna tipizzata derivata e conversione sul posto. Esplicitare perdita di informazione, zeri iniziali, nullabilità, dipendenze del SIA e reversibilità. Sottoporre ogni regola alla scelta del responsabile prima di modificare parser o DDL. Non ricostruire valori originali già persi dalle normalizzazioni storiche.

### P2.08 · Chiusura

Riunire prove di regressione e nuovi scenari su una candidata identificata per commit. Verificare installazione, eventuali migrazioni e ritorno alla versione precedente su una copia sintetica. Distinguere i risultati GitHub dalla conferma operativa del responsabile. Solo dopo tale riscontro proporre il consolidamento della versione.
