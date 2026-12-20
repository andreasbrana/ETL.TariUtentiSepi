# P2.01 · Analisi e progettazione architetturale

**P2.01 conclusa.** Il responsabile del progetto ha approvato le [tre decisioni architetturali](#decisioni-approvate) della [PR #23](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/23). La versione di riferimento resta [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/tree/v1.1.0-alpha.7). P2.01 riguarda la documentazione. Nessuna delle nuove interfacce o strutture dati è già in esercizio.

[Stato attuale e riscontri nel codice](Stato-attuale.md) · [Transizione e collaudo](Transizione.md) · [Roadmap](../../ROADMAP.md)

## Architettura di riferimento

**Mantenere un solo eseguibile e separare l’acquisizione, la trasformazione e la pubblicazione con contratti interni.** Oggi chi vuole provare la conversione di una riga deve istanziare anche la classe che può cancellare lo snapshot. In P2.02 il trasformatore dovrà funzionare su un lettore in memoria. Il pubblicatore potrà ricevere soltanto un lotto interamente validato.

L’unità di lavoro resta lo snapshot completo. Un solo componente SQL controlla la transazione, dall’acquisizione del blocco alla conferma o al rollback. Un solo componente applicativo interpreta le evidenze e decide l’esito da comunicare. Il codice di uscita e lo stato della pubblicazione restano due informazioni distinte.

| Alternativa | Vantaggio | Costo o limite |
|---|---|---|
| Dividere `Utenze` in altri file `partial` | Differenze di codice ridotte. | Tutti i metodi conservano accesso allo stato mutabile, alla connessione e ai dati parziali. |
| **Moduli interni nello stesso progetto** | Consente modifiche progressive e test isolati mantenendo la distribuzione attuale. | I confini richiedono controlli nelle prove e nella revisione del codice. Il compilatore non impedisce a un modulo di chiamarne un altro nello stesso assembly. |
| Più librerie nello stesso processo | I riferimenti di progetto possono vietare dipendenze inverse. | Cambiano compilazione, riferimenti dei test e pacchetto. Rivalutare se i controlli interni non bastano o emerge un secondo utilizzatore. |

Per un’importazione giornaliera con un solo database e una transazione locale non emerge un’esigenza di coordinamento fra servizi. Rimangono Windows, .NET Framework 4.8, progetto classico, `System.Data.SqlClient` e SQL Server 2022. La modernizzazione tecnologica appartiene a P3.

## Dipendenze consentite

Ogni freccia significa **dipende da** nel codice. Il tratteggio indica la realizzazione di un contratto. A esecuzione avviata, il coordinatore chiama le implementazioni ricevute da `Program` attraverso quei contratti.

```mermaid
flowchart TB
    P["Program e configurazione"]
    A["ImportaUltimoLotto"]
    F["SorgenteSepi"]
    S["PubblicatoreSql"]
    L["Log operativo"]
    C["Contratti applicativi"]
    T["TrasformatoreSepi"]
    R["Regole di decisione"]
    V["Tipi dei dati e degli esiti"]
    P --> A
    P --> F
    P --> S
    P --> L
    A --> T
    A --> C
    A --> R
    F -.-> C
    S -.-> C
    L -.-> C
    S --> R
    T --> V
    C --> V
    R --> V
```

Le interfacce sono definite dal chiamante applicativo. L’implementazione SQL dipende dalle regole per valutare la soglia e il riscontro del commit. Non conosce la classe che apre il CSV. I moduli di trasformazione e decisione non usano file fisici, provider SQL, configurazione INI, console o log. Le dipendenze esterne si compongono con costruttori e funzioni esplicite, come già avviene in [Program](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Program.cs#L12-L20).

## Chi fa cosa

I nomi indicano responsabilità proposte. Non è necessario creare un progetto o un’interfaccia per ogni riga.

| Componente | Responsabilità e dipendenze | Limite |
|---|---|---|
| `Program` | Interpreta argomenti, crea il GUID del tentativo prima dell’INI, seleziona opzioni, costruisce gli oggetti e gestisce l’uscita. | Nessuna query o regola sui campi. `-?` resta indipendente da INI, log su file e SQL. |
| `ImportaUltimoLotto` | Riprende la regia di `Aggiornamenti`. Usa sorgente, trasformatore, sessione di pubblicazione ed eventi. Gestisce ordine, fasi e ciclo di vita delle risorse ricevute. | Nessun percorso fisico, comando SQL o commit. |
| `SorgenteSepi` | Usa le sole opzioni di consegna. Scansiona la cartella, apre la coppia CSV/manifest, decodifica, misura e verifica l’integrità. Fornisce il ricontrollo tardivo. | Non conosce `IDatabase` né le regole su NCF o date. |
| `TrasformatoreSepi` | Applica il tracciato e le conversioni alle righe di un `TextReader` con opzioni di formato. Produce righe tipizzate e conteggi. | Nessun nome di tabella, privilegio SQL o decisione di pubblicare. |
| `PubblicatoreSql` | Incapsula `Database` e il caricamento oggi in `Utenze`. Usa `AccessoDatabase`, la mappa SQL e le regole di ammissibilità. Possiede connessione, blocco e transazione. | Non seleziona file, non li interpreta e non produce messaggi finali. |
| `VerificaCommitSql` | Su richiesta del pubblicatore apre una sola sessione indipendente, riacquisisce il blocco e passa le evidenze a `ValutaPubblicazione`. | Sola lettura. Non può avviare un secondo caricamento. |
| `Esecuzione` e regole di esito | Tengono separati GUID, lotto, conteggi, fase, tempi, evidenza di pubblicazione, errore principale e secondari. Determinano il recupero con dati tecnici filtrati. | La conoscenza dei codici del provider rimane nell’adattatore SQL. Nessun dato personale nel contesto. |
| `Log` | Riceve eventi tecnici e riepilogo. Conserva formato, indicatore di pianificazione e ripiego su standard error. | Non crea il GUID, non modifica la decisione SQL e non sceglie se rilanciare il lotto. |

## Contratti fra le fasi

Il coordinatore apre la sessione SQL prima della selezione, come in P1, e la rilascia prima del riepilogo. La sessione possiede la connessione. Soltanto `Pubblica` apre la transazione di scrittura. Il coordinatore chiude anche la consegna, che possiede i flussi. Il controllo finale conserva solo i metadati indispensabili e rimane utilizzabile a flussi chiusi.

| Operazione proposta | Risultato e condizioni |
|---|---|
| `ISorgenteSepi.Seleziona()` | Un candidato con data e riferimento opaco al file. Nessuna selezione parziale su errore di scansione. Il nome tecnico o la sua impronta seguono le regole di riservatezza esistenti. |
| `ISessionePubblicazione.GiaAcquisito(lotto)` | La presenza conclude senza aprire il CSV. L’assenza consente di leggerlo. Un errore interrompe il processo. |
| `ISorgenteSepi.Apri(candidato)` | Una consegna a durata limitata. Possiede i flussi e il lettore, controlla il manifest quando presente e verifica i byte originali, incluso il BOM quando presente. |
| `TrasformatoreSepi.Leggi(lettore, formato, avanzamento)` | Un insieme provvisorio non vuoto di righe conformi. Aggiorna `lette` e `validate` anche prima di un errore. Non espone un risultato parziale. |
| `consegna.Concludi(righe)` | Solo a fine flusso, con riscontri di consegna superati, produce `LottoValidato` e associa il controllo finale alla stessa sorgente. Il coordinatore chiude la consegna prima di procedere. Un errore di chiusura blocca il passaggio. |
| `ISessionePubblicazione.Pubblica(lottoValidato)` | Dopo il blocco rilegge il registro. Restituisce `GiaAcquisito` con zero righe oppure `Importato` con cardinalità confermata. In errore conserva anche l’evidenza di un’eventuale pubblicazione e le cause secondarie. |
| `IEventiEsecuzione.Registra(evento)` | Riceve solo metadati ammessi. Il punto di uscita usa il riepilogo dopo il rilascio, includendo eventuali guasti di log o rilascio. |

**Proprietà dei dati.** Per P2.02 mantenere un’unica `DataTable` interna, alimentata dal trasformatore e poi esposta in sola lettura, ad esempio tramite `IDataReader`. Nessuna seconda copia integrale e nessun riferimento scrivibile restituito al coordinatore. La definizione logica elenca nomi CSV, tipi, lunghezze e nullabilità. L’adattatore SQL associa ogni campo logico a una sola colonna di destinazione. Una prova dovrà confrontare entrambe le mappe con il DDL, escludendo `id`.

Leggere il CSV direttamente durante la copia massiva ridurrebbe la memoria, ma sposterebbe la scoperta di una riga finale errata dentro la transazione. La decisione approvata mantiene la validazione anticipata. Un’alternativa a memoria limitata potrà essere misurata con lo staging, prima di aprire la fase distruttiva.

**Validità del lotto.** Un solo percorso di costruzione associa dati, data, GUID, conteggio e verifica finale. Solo il risultato completo di quel tentativo è pubblicabile. Un errore a fine file o una seconda lettura fallita devono lasciare il chiamante senza un lotto riutilizzabile. Solo la sorgente può attestare la verifica della consegna.

**Ricontrollo sotto blocco.** La sorgente fornisce un’operazione senza argomenti che conserva privatamente il riferimento al file. Il pubblicatore la invoca dopo il controllo del registro e della soglia, immediatamente prima di `PreparaCaricamento`. Con manifest già verificato non occorre riaprire il CSV. In `solo_csv` senza manifest si verificano nuovamente disponibilità, dimensione, ultima modifica e assenza di manifest. Un cambiamento interrompe l’operazione in fase `IntegritaSorgente`. Il meccanismo preserva il limite di P1 sulla completezza del file.

**Esiti e guasti.** Il pubblicatore aggiorna l’evidenza prima di rilasciare la transazione. Prima dell’invio del commit un guasto richiede il tentativo di rollback. Dal momento dell’invio, `caricate` è incerto fino alla conferma o al riscontro indipendente. Il coordinatore conserva l’errore principale e aggiunge gli eventuali errori di rilascio. Il punto di ingresso traduce il risultato finale nei codici `0` e `1` secondo la [matrice P1](Stato-attuale.md#esito-e-recupero).

## Esempio di concorrenza

Due processi leggono il lotto L prima che il registro lo contenga. Il secondo può completare la validazione mentre il primo sta ancora scrivendo. Nel diagramma il primo pubblica, ma perde la risposta al commit.

```mermaid
sequenceDiagram
    participant A as Tentativo A
    participant S as SQL Server
    participant B as Tentativo B
    A->>S: Blocco, lotto L assente
    B->>S: Richiesta dello stesso blocco
    A->>S: Snapshot e registrazione di L con GUID A
    A->>S: Commit
    S--xA: Risposta persa
    S-->>B: Blocco disponibile
    B->>S: Rilegge il registro, trova L
    B->>S: Chiude senza scrivere
    Note over B: Codice 0, zero righe caricate
    A->>S: Nuova sessione, stesso blocco, sola lettura
    S-->>A: GUID A, cardinalità e snapshot coerenti
    Note over A: Codice 1, NonRipetere
```

Il secondo processo può conoscere il lotto senza averlo pubblicato. Il primo può averlo pubblicato anche con codice `1`. Per questo la chiave del lotto, l’identificativo del tentativo e l’uscita del processo hanno funzioni diverse. Se le evidenze non coincidono si applica [`Verificare`](Stato-attuale.md#esito-e-recupero).

## Decisioni approvate

Il responsabile del progetto ha confermato i seguenti principi per la separazione delle fasi ETL.

1. Un solo progetto e un solo processo, con dipendenze esplicite fra moduli interni.
2. Validazione integrale in memoria prima della pubblicazione e passaggio esplicito del lotto validato. Le regole sui valori originali restano quelle di P1.
3. Un solo componente responsabile della transazione SQL, con ricontrollo della sorgente sotto blocco e diagnosi separata del commit.

**Avvio di [P2.02](../P2.02/README.md) autorizzato.** Il disegno iniziale va letto insieme al successivo vincolo di sicurezza. L’account del servizio riceve solo `EXECUTE` sullo schema. Questo modifica il [piano di transizione](Transizione.md#percorso-per-p202) per l’accesso SQL e la distribuzione.

Le [opzioni per staging, registro, logging, riconciliazione e tipi](Transizione.md#decisioni-successive) richiedono valutazioni dedicate prima dei rispettivi interventi. L’approvazione di questo disegno non introduce tabelle, nuovi privilegi, nuove destinazioni di log o conversioni.
