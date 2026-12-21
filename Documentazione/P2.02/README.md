# P2.02 · Separazione delle fasi ETL

[Roadmap](../../ROADMAP.md#p202--separazione-delle-fasi-etl) · [Decisioni approvate](../P2.01/README.md#decisioni-approvate) · [Installazione e privilegi](../../Database/README.md#77-privilegi-di-esecuzione-p202)

> Il contratto qui descritto è quello di [P2.02](https://github.com/andreasbrana/ETL.TariUtentiSepi/tree/d93c0dda0858cc6abf1b5d0e4809b899bd3d7a2b). Per la versione con staging consultare [P2.03](../P2.03/README.md).

Rimangono un solo progetto applicativo, la validazione integrale in memoria e un unico responsabile della transazione di pubblicazione. Il nuovo requisito riguarda l’identità del processo. Il solo privilegio sullo schema `tari_utenti_sepi` è `EXECUTE`, sia con autenticazione Windows sia con login SQL. Anche la prima consultazione del registro e la verifica di un commit incerto passano attraverso procedure.

## Dal file alla pubblicazione

| Componente | Responsabilità | Verifica |
|---|---|---|
| [Program](../../ETL.TariUtentiSepi/Program.cs) | Crea il GUID prima dell’INI, collega le dipendenze, apre e rilascia la sessione, conclude il log e restituisce il codice allo scheduler. | Un GUID per tentativo, causa iniziale conservata anche dopo errori di rilascio. |
| [ImportaUltimoLotto](../../ETL.TariUtentiSepi/Classi/ImportaUltimoLotto.cs) | Coordina selezione, controllo del duplicato, acquisizione e pubblicazione tramite [contratti interni](../../ETL.TariUtentiSepi/Interfacce/ContrattiEtl.cs). | Nessun lotto valido restituisce `1`. Un duplicato noto restituisce `0` senza aprire il CSV. |
| [SorgenteSepi](../../ETL.TariUtentiSepi/Classi/SorgenteSepi.cs) | Gestisce cartella, file, manifest, stabilità e [decodifica](../../ETL.TariUtentiSepi/Classi/DecodificaCsv.cs). Passa il lettore alla trasformazione e verifica la consegna fino alla fine. | Un errore all’ultimo byte o un manifest discordante impediscono la pubblicazione. In `solo_csv` il controllo si ripete sotto blocco. |
| [TrasformatoreSepi](../../ETL.TariUtentiSepi/Classi/TrasformatoreSepi.cs) | Valida intestazione e righe, applica le regole di P1 e conserva i risultati tipizzati in una `DataTable` privata. Non richiede connessione, schema SQL o file fisico. | Le prove confrontano i valori tramite `IDataReader`, senza accedere a campi privati. |
| [LottoValidato](../../ETL.TariUtentiSepi/Classi/LottoValidato.cs) | Associa identificativo, righe e ricontrollo della consegna. L’avvio di una nuova lettura invalida quella precedente, anche se la nuova lettura fallisce. | Rifiuta righe parziali, tentativi diversi e il secondo uso prima di aprire la transazione. |
| [PubblicatoreSql](../../ETL.TariUtentiSepi/Classi/PubblicatoreSql.cs) | Governa connessione, transazione, blocco, controlli, preparazione, batch, riconciliazione, registro e commit o rollback. | Il confronto sotto blocco protegge da duplicati e lotti superati. Il conteggio viene ripetuto dopo la registrazione. |
| [VerificaCommitSql](../../ETL.TariUtentiSepi/Classi/VerificaCommitSql.cs) | Dopo una risposta persa apre una nuova sessione, riacquisisce il blocco e legge le evidenze. [RegolePubblicazione](../../ETL.TariUtentiSepi/Classi/RegolePubblicazione.cs) valuta le evidenze e contiene la regola di riduzione. | Nessun nuovo invio di dati o commit di pubblicazione. Il codice resta `1` anche quando il riscontro conferma il lotto. |

## Contratto SQL

[ProcedureSql](../../ETL.TariUtentiSepi/Classi/ProcedureSql.cs) crea i comandi `StoredProcedure` e associa i parametri. Il [DDL](../../Database/DDL/CreazioneStoredProcedure.sql) installa le seguenti procedure a testo fisso. Solo lo script amministrativo usa SQL dinamico per definirle in un’unica transazione.

| Fase | Procedure |
|---|---|
| Apertura e duplicato preliminare | `VerificaInstallazione`, `GiaAcquisito` |
| Acquisizione e controllo del blocco esclusivo della transazione | `AcquisisciBlocco`, `RichiediBlocco` |
| Controlli sotto blocco | `CercaLotto`, `VerificaSchema`, `UltimaCardinalita`, `ContaUtenti` |
| Sostituzione dello snapshot | `PreparaCaricamento`, `InserisciUtenze` |
| Registrazione e rilettura | `RegistraLotto`, `LeggiRegistrazione` |
| Riscontro su nuova connessione | `VerificaCommit` |

Le procedure di modifica verificano sia lo stato della transazione sia il blocco esclusivo. Le normali operazioni sui dati usano la catena di proprietà dello schema. `EXECUTE AS OWNER` è limitato ai controlli dei metadati, alla gestione del blocco basato sull’ID della tabella e alla preparazione con `DBCC CHECKIDENT`. Nessuna procedura applicativa decide il commit.

`SqlBulkCopy` su `UTENTI` richiederebbe accesso diretto. Un parametro tabellare richiederebbe anche [`REFERENCES` sul tipo o sul contenitore](https://learn.microsoft.com/sql/relational-databases/tables/use-table-valued-parameters-database-engine#permissions). [BatchUtenze](../../ETL.TariUtentiSepi/Classi/BatchUtenze.cs) invia invece un parametro `nvarchar(max)` contenente un array JSON di massimo 10.000 righe. Ogni riga è un array di 30 valori. La mappa risolve i campi per nome e usa un ordine interno fisso per evitare di ripetere i nomi a ogni riga. I percorsi `strict` di `OPENJSON` devono restare allineati alla mappa. Il [test dei 30 valori](../../Tests/P0.04-bis/PubblicazioneSql.cs) li confronta con valori attesi indipendenti.

La procedura verifica formato e numero di righe prima dell’inserimento. Le colonne testuali passano da `nvarchar(max)` per evitare troncamenti nella proiezione. Le date del CSV restano `gg-MM-aaaa`, le date interne sono ISO e i decimali usano il punto nel solo parametro. `NULL` e stringa vuota restano distinti. Un solo limite di copia comprende serializzazione e invio di tutti i batch. L’inserimento ordinario attiva vincoli e trigger. Il log non contiene il parametro.

## Collaudo

| Suite | Prove | Evidenza |
|---|---:|---|
| [Parser e cardinalità](../../Tests/P0.03/) | 230 | Lettura in memoria, valori, limiti, tracciato e invalidazione |
| [Esiti](../../Tests/P0.04/) | 139 | Ordine delle operazioni, due nuove prove sui lotti, codici, log e recupero |
| [SQL Server 2022 Express](../../Tests/P0.04-bis/) | 338 | 169 per modalità. I nuovi casi verificano privilegi, installazione, rifiuto dei batch non validi e valori pubblicati |

Il confronto parte dalle [689 prove di P1](../../Tests/P1.06/README.md#risultati). Per simulare la negazione di un’operazione, il collaudo nega `EXECUTE` sulla procedura corrispondente. I tentativi diretti di lettura e scrittura con il login ETL devono fallire con SQL 229. La sessione amministrativa isolata esamina lo stato e prova separatamente i vincoli. Restano le prove di concorrenza, interruzione alla riga 10.001, manifest tardivo, rollback, risposta persa al commit, DPAPI e TLS.

### Misure di carico

Confrontare le sostituzioni di snapshot di pari dimensione su `windows-2022` e SQL Server 2022 Express, con dati sintetici da circa 220 byte per riga. Il [riferimento precedente a P2.02](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50660963931) ha impiegato 3,00–3,01 s per 66.820 righe e 3,21–3,22 s per 100.000. Il riferimento non misura la memoria.

Nei log GitHub cercare `[P1.01]` con `righe=` per preparazione, copia, durata totale e massimo osservato della memoria residente del processo. Le righe `operazione=blocco` misurano separatamente l’attesa con contesa forzata. La PR di P2.02 riporta le esecuzioni e il confronto. Le VM sono effimere. Le misure servono a verificare il margine dei timeout su dati sintetici, con tempi di rete e limite dello scheduler da verificare in esercizio.

## Distribuzione

Applicare la [procedura di aggiornamento a scheduler fermo](../../Database/README.md#77-privilegi-di-esecuzione-p202) anche partendo da alpha.7. Cambiano le procedure e le autorizzazioni del ruolo. Restano invariati tabelle, dati storici, INI, riga di comando e regole di normalizzazione. Le query manuali richiedono un account di controllo separato. La verifica operativa resta distinta dal collaudo GitHub.

La riconciliazione in esercizio controlla i conteggi e la registrazione. La verifica puntuale dei 30 valori appartiene al collaudo e non introduce una nuova regola di riconciliazione in produzione.
