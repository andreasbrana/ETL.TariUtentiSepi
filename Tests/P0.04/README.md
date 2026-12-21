# Test di regressione P0.04

Da Developer Command Prompt di Visual Studio 2022 v17.14, nella radice del repository, eseguire i comandi seguenti.

```bat
msbuild Tests\P0.04\VerificaP004.csproj /t:Rebuild /p:Configuration=Release
Tests\P0.04\bin\Release\VerificaP004.exe
```

Il progetto compila anche l'applicazione. Ogni prova esegue il percorso che restituisce il codice di uscita a `Main`, con un INI, un log e file sintetici in una cartella temporanea dedicata. La suite restituisce `0` se tutte le prove riescono e `1` se almeno una fallisce.

Le prove controllano il codice restituito, i messaggi in console e nel log, l'ordine delle chiamate e il rilascio del database. Coprono la guida, i parametri, la configurazione, la disponibilità del log e della cartella, la scelta del lotto più recente, la consultazione del registro, la lettura del CSV, il controllo della cardinalità e la scrittura. Verificano anche la distinzione tra un errore prima della scrittura e un errore di log dopo il commit.

Le implementazioni di prova di `ISorgenteSepi` e `ISessionePubblicazione` simulano separatamente l’acquisizione e la pubblicazione. Alcuni casi usano il parser reale o tentano la consultazione del registro con una connessione assente. Nessun test apre connessioni di rete o richiede dati operativi.

P0.06 aggiunge 13 casi per le due modalità di autenticazione. Verificano la protezione delle opzioni TLS durante apertura e riconnessione, l'isolamento dei valori nella stringa di connessione e il rifiuto senza accesso al database di configurazioni ambigue, incomplete o con password in chiaro.

## P0.07 – Tracciabilità

P0.07 aggiunge cinque casi dedicati a GUID distinti per lo stesso lotto, nome file riservato, argomenti errati, registro inaccessibile e rilascio fallito dopo il commit. Per ogni avvio di importazione la suite verifica anche la durata non decrescente, l'identificativo comune fra console e log, il riepilogo, la categoria in caso di errore e l'assenza di percorsi o valori riservati. Con il log indisponibile dopo il commit, il riepilogo su standard error deve conservare il numero di righe pubblicate.

## P0.08 – Consegna e integrità del CSV

Le [26 prove aggiuntive](ConsegnaCsv.cs) portano la suite a 74 casi. Verificano la configurazione delle due modalità, la lettura del manifest, i conteggi, i byte originali UTF-8 con BOM o Windows-1252 e il rifiuto delle alterazioni. Le prove controllano anche l'assenza di scritture dopo una validazione fallita e il divieto di ripiego su `solo_csv` con un manifest errato. Nessuna prova deve utilizzare file di produzione.

## P1.01 – Configurazione dei timeout

Le [45 prove aggiuntive](TimeoutSql.cs) portano la suite a 119 casi. In entrambe le modalità di lancio verificano l’INI precedente, l’indipendenza dei due limiti, gli estremi ammessi e gli errori di formato, intervallo o duplicazione. Una configurazione errata deve produrre codice `1` e categoria `Configurazione` prima di aprire il log e senza chiamare `Connette`. Un ulteriore caso controlla il riconoscimento di un timeout incapsulato senza riportare il testo riservato dell’eccezione.

## P1.02 – Guasti concatenati e recupero

Le [14 prove aggiuntive](Recupero.cs) portano la suite a 133 casi. In entrambe le modalità si simulano errori di registro, lettura, copia, rilascio e scrittura del log, anche in sequenza. Sono coperti il commit confermato e il duplicato. Un timeout secondario non deve autorizzare il rilancio.

La suite distingue standard output e standard error. Per ogni errore controlla che lo standard error riporti un solo fallimento e una sola indicazione di recupero. Se disponibile, il file di log deve contenere lo stesso riepilogo. La valutazione del registro verifica anche l’azione per lotti assenti, superati, confermati o incerti.

## P1.03 – Consegna del tracciato SEPi

Le [quattro prove aggiuntive](ConsegnaCsv.cs) portano la suite a 137 casi. Con `estensione=.txt` verificano la lettura dei flussi con e senza manifest, la protezione del nome nel log e il rifiuto di una colonna aggiuntiva prima della scrittura, con codice `1` e contatori a zero.

## Collaudo su Windows con SQL Server isolato

Il [collaudo automatizzato P0.04-bis](../P0.04-bis/) comprende le prove di disconnessione di P0.05-bis. I test locali controllano anche la decisione da prendere in base a lotto, identificativo, cardinalità e presenza di snapshot successivi.

Usare esclusivamente dati sintetici e una configurazione di collaudo. Eseguire l'applicazione con `-a` e `-a -p`, leggere subito `$LASTEXITCODE` in PowerShell e confrontare log e contenuto di entrambe le tabelle prima e dopo ciascuna prova.

| Scenario | Codice | Controllo |
|---|---:|---|
| Lotto nuovo e valido | 0 | Snapshot sostituito e lotto registrato nella stessa transazione |
| Stesso lotto ripresentato | 0 | Nessuna modifica, log con lotto già acquisito |
| File assente, CSV non conforme o riduzione oltre soglia | 1 | Nessun nuovo lotto e snapshot precedente invariato |
| Lettura del registro negata | 1 | Nessun tentativo di caricamento |
| Errore di copia o di inserimento nel registro | 1 | Verificare il rollback di entrambe le operazioni |
| Connessione interrotta durante il commit | 1 | Verificare il riscontro dopo la riconnessione. Riprovare solo se il lotto risulta assente e ripetibile |

## P2.02 – Separazione delle fasi ETL

Le [due prove sul lotto validato](ConsegnaCsv.cs) portano il totale a 139. Un tentativo diverso o una seconda pubblicazione non possono riusare il risultato. Una nuova acquisizione con manifest errato invalida il lotto precedente.

## P2.04 – Registro delle esecuzioni

Le [9 prove del registro](RegistroEsecuzioni.cs) portano la suite a 148 casi. Il test intercetta le schede inviate a SQL e verifica la sequenza prima della pubblicazione, GUID e modalità, dati esclusi, fallimenti dell’INI, della connessione e del log, indisponibilità simultanea di SQL e disco e distinzione fra duplicato, commit confermato ed esito incerto. I file vengono creati soltanto nella cartella temporanea della prova.
