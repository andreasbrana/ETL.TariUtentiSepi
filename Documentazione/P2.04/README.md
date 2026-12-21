# P2.04 – Registro delle esecuzioni

[Roadmap](../../ROADMAP.md#p204--registro-delle-esecuzioni) · [Installazione](../../Database/README.md#installazione-e-aggiornamento-a-p204) · [Prove SQL Server 2022](../../Tests/P0.04-bis/README.md#p204--registro-delle-esecuzioni)

Per stabilire se un lotto è stato pubblicato si consulta `UTENTI_AGGIORNAMENTI`. Per ricostruire i tentativi si consulta `UTENTI_ESECUZIONI`. Lo stesso lotto può comparire più volte nella seconda tabella. Solo il tentativo che ha pubblicato lo snapshot ha lo stesso GUID della registrazione del lotto.

## Ciclo di vita

Ogni comando valido `-a` o `-a -p` riceve un nuovo GUID e un istante UTC prima della lettura dell’INI. L’aiuto e gli errori di sintassi della riga di comando sono esclusi. La configurazione e il formato dei CSV restano invariati.

| Momento | Stato registrato | Conseguenza di un guasto del registro |
|---|---|---|
| Database verificato | `Connessione`, GUID, avvio e modalità manuale o pianificata | Arresto prima di cercare il file |
| Selezione | `Registro` e lotto, prima di cercarlo fra i pubblicati | Arresto prima della lettura del CSV |
| Validazione integrale | `Caricamento`, righe lette e validate | Arresto prima della transazione e dello staging |
| Uscita dalla sessione, anche dopo rollback | Fase di errore o `Fine`, conteggi, evidenza, codice, categoria in errore, recupero, fine UTC e durata in millisecondi | Codice `1`, esito locale e riscontro manuale |

[RegistroEsecuzioni](../../ETL.TariUtentiSepi/Classi/RegistroEsecuzioni.cs) trasmette solo i metadati elencati. Il registro esclude contenuto e nome del CSV, percorsi, messaggi liberi, indirizzi di rete, account e credenziali. `scartate` è la differenza fra righe lette e validate. Dopo un rollback una riga validata resta tale. La durata è misurata con un cronometro monotono fino alla preparazione della scheda.

Ogni invocazione di [RegistraEsecuzione](../../Database/DDL/CreazioneStoredProcedure.sql) usa una connessione dedicata, senza pooling o arruolamento, con timeout di 5 secondi per la connessione e 5 per il comando. La procedura rifiuta transazioni del chiamante, serializza la scrittura per GUID e verifica il risultato prima di confermarlo. `PubblicatoreSql` mantiene la responsabilità esclusiva della transazione di pubblicazione. Il registro tecnico non partecipa alla decisione sui duplicati né alla verifica del commit.

La chiusura SQL precede l’annuncio del successo nel log. Se il log finale fallisce, l’ETL tenta di correggere il codice da `0` a `1` con categoria `Log` a parità di GUID, lotto, conteggi ed evidenza. Un arresto improvviso fra questi passaggi può lasciare il registro e il log disallineati. Confrontare anche il risultato dello scheduler.

## Lettura operativa

Il DBA riserva la scrittura ordinaria al servizio tramite `EXECUTE`, assegna la lettura del registro tecnico ai soli operatori autorizzati e disciplina conservazione, archiviazione e cancellazione secondo la politica dell’ente. Non occorre concedere al servizio accesso diretto alle tabelle. Nessuna eliminazione automatica da parte dell’ETL o dello strumento di recupero.

```sql
SELECT TOP (50) id_esecuzione, modalita, avvio_utc, lotto, fase,
       lette, validate, scartate, caricate, evidenza, codice,
       categoria, recupero, fine_utc, durata_ms
FROM tari_utenti_sepi.UTENTI_ESECUZIONI
ORDER BY avvio_utc DESC, id_esecuzione;
```

| Evidenza | Significato | Azione |
|---|---|---|
| `Confermata` | Il commit è confermato, anche se il processo ha restituito `1` | `NonRipetere`. Verificare l’eventuale errore successivo. |
| `GiaAcquisito` | Un altro tentativo ha già pubblicato il lotto | `NonRipetere`. Solo il registro tecnico riceve nuove scritture. |
| `NonPubblicata` | Nessuna riga pubblicata da questo tentativo | Seguire il valore di `recupero`. Anche un lotto superato richiede `NonRipetere`. |
| `Incerta` | Esito non dimostrato, `caricate` a `NULL` | `Verificare`. Sospendere i rilanci e riconciliare con il DBA. |
| `NULL` | Tentativo aperto, interrotto o chiusura non acquisita | Verificare se il processo è ancora attivo. Non dedurre un rollback. |

In caso di dubbio confrontare il GUID nel log e nello scheduler con `UTENTI_AGGIORNAMENTI`, la cardinalità e lo snapshot secondo le [istruzioni di recupero](../../README.md#p102--recupero-dopo-un-errore). Una riga aperta può coesistere con un lotto già pubblicato. Il registro tecnico e il file locale non autorizzano rilanci automatici.

## Appoggio locale e recupero amministrativo

1. Prima della distribuzione predisporre `EsecuzioniDaRecuperare` su disco locale accanto all’eseguibile e all’INI. Limitare al servizio la creazione, scrittura e rinomina dei file in quella sottocartella. Riservare il controllo e il recupero agli amministratori. Non concedere scrittura sull’eseguibile o sulla cartella di installazione.
2. Quando l’avvio non raggiunge SQL (anche per INI o log non disponibili) o una scrittura SQL manca di conferma, il processo restituisce `1` e tenta di conservare `<GUID>.json`. Scrive prima un `.tmp` esclusivo, forza la scrittura su disco e lo rinomina. Non importare file parziali. Se anche il disco è indisponibile, conservare lo standard error dello scheduler, inclusa la segnalazione `AppoggioLocale`. Un’interruzione forzata può impedire la creazione di qualsiasi file.
3. Verificare il GUID contro il log o lo standard error e identificare il database corretto dai riferimenti di esercizio. Controllare la provenienza del file e gli accessi alla cartella, perché il JSON è privo di firma. Se SQL non era raggiungibile, il file non può attestare la destinazione. I parametri devono essere confermati dall’amministratore.
4. Usare [Recupera-Esecuzione.ps1](../../Strumenti/Recupera-Esecuzione.ps1) con Windows PowerShell 5.1, autenticazione integrata e certificato attendibile. L’identità amministrativa richiede lettura, inserimento e aggiornamento sul solo registro tecnico, oltre all’esecuzione della procedura. La prima chiamata verifica destinazione e GUID in lettura. Solo dopo il confronto applicare la seconda.

```powershell
$parametri = @{
    File = 'C:\ETL\EsecuzioniDaRecuperare\11111111-2222-4333-8444-555555555555.json'
    IdEsecuzione = '11111111-2222-4333-8444-555555555555'
    Server = 'sql.esempio.invalid\TARI'
    IstanzaAttesa = 'SQL01\TARI'
    Database = 'Tari'
}
.\Strumenti\Recupera-Esecuzione.ps1 @parametri
# Dopo aver verificato il riepilogo
.\Strumenti\Recupera-Esecuzione.ps1 @parametri -Applica
```

Lo strumento confronta `SERVERPROPERTY('ServerName')` e `DB_NAME()` con i valori attesi sulla stessa connessione. Il GUID deve coincidere con nome e contenuto del file. La procedura ricontrolla il GUID e i permessi, accetta solo un errore, inserisce il tentativo assente oppure completa quello aperto e compatibile. Un esito finale identico è idempotente. Un esito finale diverso blocca l’operazione, anche quando il server aveva già scritto `0` e il client aveva perso la risposta. Conservare entrambe le evidenze e demandare la riconciliazione al DBA. Il recupero non scrive nelle due tabelle di pubblicazione e conserva il file originale.
