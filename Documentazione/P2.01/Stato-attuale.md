# P2.01 · Come viene pubblicato un lotto oggi

[Proposta architetturale](README.md) · [Roadmap](../../ROADMAP.md) · [Collaudo P1](../../Tests/P1.06/README.md)

Analisi statica di [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/tree/v1.1.0-alpha.7), commit [`4e0bbe0`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/4e0bbe04adc4926e0efd2f1022a645e61dddcfb5). I collegamenti al codice puntano al tag per consentire il confronto dopo il refactoring.

## Dal file allo snapshot

Il processo apre la connessione **prima** di cercare il lotto. Apre invece la transazione di pubblicazione **dopo** aver validato l’intero file. Fra questi due momenti un’altra esecuzione può pubblicare lo stesso lotto o uno più recente.

```mermaid
sequenceDiagram
    participant A as Program e Aggiornamenti
    participant U as Utenze
    participant S as SQL Server
    A->>S: Connessione e verifica oggetti
    A->>A: Selezione del lotto
    A->>S: Prima lettura del registro
    alt Lotto già acquisito
        A->>A: Salta il CSV, zero righe
    else Lotto assente dal registro
        A->>U: OttieneDati
        U->>U: Verifica CSV e consegna
        U-->>A: Lettura completata
        A->>U: SovrascriveDati
        U->>S: Transazione e blocco
        U->>S: Rilettura del registro
        alt Duplicato o lotto superato
            U-->>A: Nessuna sostituzione
        else Lotto ammissibile
            U->>S: Schema e soglia eventuale
            opt solo_csv senza manifest
                U->>U: Ricontrollo sorgente
            end
            U->>S: Prepara, copia e conta
            U->>S: Registra, rilegge e riconta
            U->>S: Commit
            opt Risposta al commit persa
                U->>S: Nuova sessione e blocco
                U->>S: Sola verifica
            end
        end
    end
    A->>A: Rilascio e comunicazione esito
```

Il diagramma sintetizza le chiamate intermedie. Se una verifica fallisce, le attività successive di pubblicazione vengono saltate. Gli esiti sono distinti nella [tabella di recupero](#esito-e-recupero).

## Responsabilità e punti di accoppiamento

La [soluzione](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi.slnx) contiene un solo [progetto applicativo](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/ETL.TariUtentiSepi.csproj) con inclusioni esplicite. `Metrica.cs`, `Odonimi.cs` e `Interface1.cs` non sono compilati nel progetto. `Utilità.cs` è compilato ma la selezione del lotto usa la logica di `Aggiornamenti`. Il codice commentato per gli odonimi non descrive una trasformazione attiva.

| Componente attuale | Responsabilità effettiva | Conseguenza per il progetto |
|---|---|---|
| [Program](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Program.cs#L12-L95) | Interpreta `-?`, `-a` e `-a -p`, crea gli oggetti, gestisce risorse, uscita e guasti finali. | Conservare il rilascio del database prima della conclusione positiva. |
| [Configurazione](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Configurazione.cs) e [AccessoDatabase](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/AccessoDatabase.cs) | Leggono INI e opzioni CSV, controllano i timeout e aprono sessioni con autenticazione Windows o SQL via DPAPI e TLS verificato. | La sorgente oggi recupera le opzioni da `IDatabase.Configurazione`. Separare le opzioni esposte a ciascun componente. |
| [Database](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Database.cs) e [IDatabase](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Interfacce/IDatabase.cs) | Connessione, verifica di esistenza di schema e tabelle, prima ricerca per uguaglianza della data. L’interfaccia espone `SqlConnection`. | La prima lettura evita lavoro inutile. Un errore di lettura non equivale a lotto assente. I controlli di esistenza non validano l’intero DDL. |
| [Aggiornamenti](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Aggiornamenti.cs#L21-L101) | Scansiona la cartella, sceglie il massimo `yyyyMMdd` valido, consulta il registro, avvia lettura e scrittura. | Mescola regia e filesystem. Se il file selezionato è errato non ripiega su uno precedente. |
| [IUtenze](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Interfacce/IUtenze.cs) e [Utenze](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L18-L72) | `OttieneDati()` e `SovrascriveDati()` comunicano tramite `_tabellaDati`, `_datiValidati` e `_soloCsv`. La stessa istanza conserva anche la transazione. | La firma non esprime il prerequisito della scrittura. Una lettura fallita deve invalidare anche l’acquisizione precedente. |
| [Utenze.Commit](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.Commit.cs) | La stessa classe parziale apre una nuova sessione, legge le evidenze e le interpreta con `ValutaPubblicazione`. | Si può isolare la decisione pura mantenendo la rilettura nell’accesso SQL. |
| [Log](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Log.cs), [Esecuzione](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Esecuzione.cs) ed [ErroreProcedura](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Eccezioni.cs) | `Log` crea il contesto e cambia la fase. Più componenti aggiornano i contatori. La classificazione conosce anche `SqlException`. | Separare lo stato del tentativo dalla scrittura del log. Conservare causa iniziale, errori secondari e priorità delle prove di pubblicazione. |

## Contratto dei dati

- **Consegna.** [ManifestCsv](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/ManifestCsv.cs) controlla lotto, byte, SHA-256 e record. Il manifest è obbligatorio per impostazione predefinita. Anche con `solo_csv` un manifest presente va verificato. Solo la sua assenza effettiva consente il controllo di stabilità. [Durante e dopo la lettura](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L337-L423) contano dimensione, ultima modifica e arrivo tardivo del manifest. Un file stabile troncato dopo una riga completa può comunque passare senza riscontro all’origine.
- **Decodifica.** Il [lettore](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L443-L517) usa Windows-1252 o UTF-8 esplicito, controlla il BOM e la coda UTF-8. L’impronta riguarda i byte originali, incluso l’eventuale BOM. Il [parser](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L519-L619) usa una riga fisica per record, ignora righe bianche, tratta le virgolette come testo e rimuove un solo delimitatore terminale quando previsto. Esige 30 nomi univoci, in ordine libero, e altrettanti campi.
- **Memoria.** Il lotto completo risiede in una `DataTable` fino alla pubblicazione. Il costo cresce con le righe. I batch SQL non limitano la memoria occupata da questa tabella. Non c’è staging SQL nella versione esaminata.

La [mappa applicativa](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L108-L162) collega 30 campi alle [30 colonne dati di UTENTI](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Database/DDL/CreazioneTabelle.sql#L46-L125). La chiave tecnica `id` è generata da SQL Server e non identifica la stessa utenza fra snapshot. Le [conversioni](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L266-L330) spiegano perché la riconciliazione futura dovrà confrontare i valori trasformati.

| Campi | Regola da mantenere |
|---|---|
| 22 testi ordinari | Valore conservato, inclusi zeri iniziali, spazi e stringhe vuote. Limite `nvarchar` in unità UTF-16, senza troncamenti. |
| Foglio, Numero, Subalterno e Fonte aggiornamento NCF | Rimuovere spazi esterni, zeri iniziali e suffisso `,00` in quest’ordine. Risultato vuoto a `NULL`. Fonte indipendente da NCF. |
| NCF e Superficie | Formato italiano. Vuoto o zero a `NULL`. NCF positivo intero `smallint` e superficie positiva `decimal(10,2)`, senza arrotondare. |
| Inizio e fine occupazione | Solo `gg-MM-aaaa` nel CSV, `date` in SQL. Inizio obbligatorio e fine assente oppure non anteriore all’inizio. |

## Confine della transazione

1. [Il blocco esclusivo](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L652-L703) appartiene alla transazione e identifica `UTENTI` tramite `OBJECT_ID` nel database. Tutti i lotti competono per la stessa risorsa. La query con `UPDLOCK, HOLDLOCK` riconosce prima un duplicato, anche storico, e poi un eventuale lotto più recente.
2. [I controlli prima della sostituzione](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L763-L800) verificano `id_esecuzione`, tipi e nullabilità dei quattro campi tipizzati, [soglia facoltativa](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L710-L756) e consegna residua. La soglia usa `data_ora DESC, aggiornamento DESC`. L’ordine dei lotti per concorrenza e riscontro del commit usa la data del lotto. Unificare questi criteri cambierebbe la semantica.
3. [PreparaCaricamento](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Database/DDL/CreazioneStoredProcedure.sql#L40-L66) verifica transazione e blocco, esegue `DELETE WITH (TABLOCKX)` e reimposta l’identità come proprietario. Il ruolo `etl_tari_caricamento` riceve `EXECUTE` sulla procedura e `SELECT, INSERT` sulle due tabelle. L’ETL non richiede `ALTER` o `DELETE` diretti.
4. [SqlBulkCopy](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L186-L217) usa `KeepNulls`, `CheckConstraints` e `FireTriggers`. Tutti i batch da 10.000 righe condividono la transazione. La [riconciliazione](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L220-L264) conta le righe, registra il lotto, verifica cardinalità e GUID e riconta dopo eventuali trigger. Una modifica di contenuto a parità di conteggio può sfuggire.
5. [UTENTI_AGGIORNAMENTI](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/Database/DDL/CreazioneTabelle.sql#L159-L181) ha per chiave la data del lotto. Il GUID può mancare nello storico. La tabella documenta le pubblicazioni riuscite. Non registra tutti gli avvii. Il [commit e il rollback](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.cs#L802-L847) restano responsabilità di un solo componente.

I [limiti di attesa](../../README.md#124-timeout-sql-p101) valgono per singola operazione. Connessione iniziale 15 s, blocco 10 s, preparazione e copia rispettivamente 60 e 120 s predefiniti e configurabili. Per la verifica del commit si usano una nuova connessione da 5 s, il blocco da 10 s e la query da 15 s. P1 non ha misurato un limite complessivo dello scheduler.

## Esito e recupero

La tabella presuppone che non intervengano ulteriori guasti. Con `caricate=incerto` la priorità è sempre `Verificare`. I [criteri di rilettura](https://github.com/andreasbrana/ETL.TariUtentiSepi/blob/v1.1.0-alpha.7/ETL.TariUtentiSepi/Classi/Utenze.Commit.cs#L96-L126) confrontano il tentativo con la sua registrazione e `UTENTI` con il lotto più recente, anche se diverso.

| Evento | Codice | Righe caricate e azione |
|---|---:|---|
| Nessun file valido, CSV non conforme o errore di configurazione | 1 | Zero, `Correggere`. |
| Lotto già acquisito, prima della lettura o sotto blocco | 0 | Zero, nessuna scrittura nelle tabelle. |
| Lotto inedito superato da una data successiva | 1 | Zero, `NonRipetere`. |
| Timeout di preparazione o copia con rollback confermato | 1 | Zero, `Riprovare` dopo la rimozione della causa. |
| Rollback non confermato o riscontro del commit non conclusivo | 1 | Incerto, `Verificare`. |
| Risposta al commit persa, tentativo confermato alla rilettura | 1 | Cardinalità riconciliata, `NonRipetere`. |
| Risposta persa, lotto assente con stato coerente | 1 | Zero, `Riprovare` se ancora attuale, `NonRipetere` se superato. |
| Commit confermato, guasto successivo al rilascio o al log | 1 | Cardinalità confermata, `NonRipetere`. |
| Pubblicazione e conclusione regolari | 0 | Cardinalità riconciliata. |

Un codice `1` da solo non autorizza il rilancio. Il riscontro usa una sola nuova sessione, in transazione `Serializable` con lo stesso blocco. Non ripete la scrittura né il commit.
