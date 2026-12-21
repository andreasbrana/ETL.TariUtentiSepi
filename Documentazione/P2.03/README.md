# P2.03 · Staging SQL

[Roadmap](../../ROADMAP.md#p203--staging-sql) · [Alternative considerate](../P2.01/Transizione.md#p203--staging-sql) · [Distribuzione e ripristino](../../Database/README.md#77-privilegi-di-esecuzione-p202) · [Prove SQL](../../Tests/P0.04-bis/README.md#p203--staging-sql)

L’ETL completa la validazione in memoria e trasferisce il lotto in una tabella locale alla sessione. Prima di cancellare lo snapshot verifica di avere in SQL tutte le posizioni attese per il tentativo in corso. Lo staging dura una sola pubblicazione. Le due tabelle applicative, il tracciato SEPi, l’INI e gli esiti per lo scheduler restano invariati.

## Dalla validazione al commit

[PubblicatoreSql](../../ETL.TariUtentiSepi/Classi/PubblicatoreSql.cs) mantiene un’unica transazione e il blocco esclusivo di P0.05. Un duplicato o un lotto superato si ferma prima della creazione della temporanea.

| Passaggio | Operazione | Controllo |
|---|---|---|
| Apertura | La procedura `VerificaInstallazione` restituisce il numero di contratto 203. | Un abbinamento con la versione P2.02 si ferma prima della lettura del CSV. |
| Staging | Dopo i controlli su registro, schema e soglia, [CopiaUtenzeSql](../../ETL.TariUtentiSepi/Classi/CopiaUtenzeSql.cs) crea la temporanea e invia a `CaricaStaging` gruppi fino a 10.000 righe. | La [mappa](../../ETL.TariUtentiSepi/Classi/BatchUtenze.cs) conserva le prime 30 posizioni del JSON di P2.02. La posizione 31 contiene il progressivo del record validato, a partire da 1 e senza ripartire a ogni gruppo. |
| Verifica | `VerificaStaging` confronta la cardinalità con quella del lotto in memoria. | La chiave primaria rende univoco il progressivo. Per N righe tutte le posizioni devono essere fra 1 e N, con il GUID del tentativo e l’identificativo della transazione SQL corrente. |
| Consegna | In modalità solo CSV senza manifest, la sorgente ricontrolla il file dopo lo staging. | Una variazione rilevabile o un manifest tardivo fermano il caricamento prima della cancellazione. |
| Sostituzione | `PreparaCaricamento` ripete la verifica prima di cancellare e reimpostare l’identità. `InserisciUtenze` ricontrolla lo staging, trasferisce gli intervalli ordinati per progressivo e rimuove la temporanea. | Un inserimento per gruppo di 10.000 record, salvo l’ultimo. Restano attivi vincoli, indici e trigger. Il progressivo non sostituisce la chiave tecnica di `UTENTI`. |
| Conferma | Riconciliazione di `UTENTI`, registrazione, rilettura e secondo conteggio, quindi commit. | La [diagnosi del commit](../../ETL.TariUtentiSepi/Classi/VerificaCommitSql.cs) consulta solo le tabelle persistenti da una nuova connessione. |

I controlli di P2.03 identificano anomalie di conteggio, posizione e appartenenza. Una modifica di contenuto che preserva questi elementi può passare inosservata. Il confronto esatto dei valori con le rispettive molteplicità rientra in [P2.06](../P2.01/Transizione.md#p206--riconciliazione-estesa).

## Isolamento e privilegi

La [definizione di `#UtenzeSepi`](../../ETL.TariUtentiSepi/Classi/StagingUtenze.sql) è incorporata nell’eseguibile. Il solo comando testuale inviato da [ProcedureSql](../../ETL.TariUtentiSepi/Classi/ProcedureSql.cs) crea la tabella locale in `tempdb`. È un batch fisso senza parametri, dati o nomi ricavati dalla configurazione. Una temporanea creata all’interno di una stored procedure verrebbe eliminata al ritorno dalla chiamata.

Le letture e scritture passano dalle [procedure](../../Database/DDL/CreazioneStoredProcedure.sql). Il servizio conserva il solo `EXECUTE` sullo schema. Non servono `CREATE TABLE` nel database applicativo, `REFERENCES`, diritti sulle tabelle o privilegi di monitoraggio. I testi usano esplicitamente `Latin1_General_100_CI_AS_SC` anche se la collation di `tempdb` è diversa.

Il rollback annulla anche la creazione della temporanea. Se la connessione cade, SQL Server rilascia gli oggetti della sessione. Il pooling è disabilitato. Non è previsto il riuso delle righe intermedie dopo un errore. Prima di rilanciare seguire le [indicazioni di recupero](../../README.md#p102--recupero-dopo-un-errore).

## Costi e limiti

Il trasferimento intermedio occupa spazio in `tempdb` e prolunga il blocco applicativo. La cancellazione e il blocco esclusivo sulla tabella di destinazione iniziano solo dopo il completamento dello staging. Il [limite di copia](../../README.md#124-timeout-sql-p101) copre i due passaggi insieme. Il cronometro si ferma durante il ricontrollo della consegna e la preparazione, che ha il proprio timeout. Una scadenza prima del commit richiede il rollback dell’intera transazione.

Confrontare tempi e memoria residente sulle [stesse dimensioni di prova](../../Tests/P0.04-bis/README.md#p203--staging-sql) del riferimento [P2.02](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/24). P2.03 aggiunge il campionamento delle pagine temporanee del login di prova. Verificare in esercizio lo spazio disponibile in `tempdb`, le attese degli altri processi e il margine dello scheduler sulla rete operativa.
