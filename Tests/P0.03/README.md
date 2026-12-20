# Test di regressione P0.03 e P0.03-bis

Programma console di collaudo con riferimento al progetto applicativo e accesso ai componenti interni tramite `InternalsVisibleTo`, senza pacchetti NuGet aggiuntivi.
P2.02 verifica direttamente il risultato di `TrasformatoreSepi` con un lettore in sola lettura e il rifiuto delle righe di un tentativo invalidato. Utilizza esclusivamente dati sintetici in memoria, non legge INI operativi e non apre connessioni SQL.

Da Developer Command Prompt di Visual Studio 2022 v17.14, nella radice del repository:

```bat
msbuild Tests\P0.03\VerificaP003.csproj /t:Rebuild /p:Configuration=Release
Tests\P0.03\bin\Release\VerificaP003.exe
```

Il risultato è riportato per ciascun test. L'exit code del programma di test è 0 se tutti i test superano le verifiche, 1 in caso contrario. Non si tratta dell'exit code dell'applicazione ETL (intervento P0.04).

## Casistiche del parser (P0.03-bis)

Il programma comprende 230 test sintetici, inclusi quelli di regressione P0.03. Sono esercitati sia il percorso basato su `TextReader` sia la lettura da `Stream` con byte sintetici e le codifiche effettive:

- Tracciato con e senza separatore terminale; preservazione dell'ultimo campo informativo, anche se vuoto.
- Terminatore mancante o in eccesso nell'intestazione e nei record; rifiuto dei flussi privi di record utili.
- Virgolette letterali, incluse virgolette iniziali non bilanciate; rifiuto dei separatori nei valori quando alterano il numero di campi.
- Codifica Windows-1252 con caratteri accentati e apostrofo tipografico, UTF-8 con e senza BOM.
- Rifiuto di codifiche non supportate, BOM incompatibili e sequenze di byte non valide in UTF-8.
- Invalidazione di un'acquisizione precedente dopo errore di decodifica.

I test verificano anche i valori effettivamente conservati nella tabella in memoria. Non comprendono il collaudo con INI operativo, il database o dati personali reali.

## P0.09 – Numeri e date

Le 58 prove aggiuntive verificano il tipo e il valore in memoria di NCF, superficie e date, gli zeri numerici e i campi facoltativi vuoti. Coprono l'anno bisestile, la parità e l'ordine delle date, il formato italiano, le migliaia, le frazioni di metro quadrato e i limiti SQL. Ogni caso negativo segue una riga valida e verifica riga e colonna nella diagnostica, contatori e blocco della scrittura.

## P1.01-bis – Formato delle date di occupazione

Le 16 prove aggiuntive verificano il formato esatto `gg-MM-aaaa` nel CSV e la fine facoltativa. Una data con barre, separatori misti o spazi esterni e una data di calendario impossibile invalidano il lotto anche dopo una riga valida.

## P0.09 – Identificativi catastali

Le 48 prove dedicate a Foglio, Numero e Subalterno ripetono per ciascun campo 14 casi validi e 2 rifiuti. Controllano testo alfanumerico, barre, zeri iniziali, suffisso `,00`, spazi interni ed esterni e conversione in `NULL`. I casi limite verificano otto e nove unità UTF-16 dopo la normalizzazione, anche con un carattere supplementare. Un valore troppo lungo dopo una riga valida invalida l'intero lotto.

## P0.09 – Fonte aggiornamento NCF

Le 16 prove sulla fonte verificano la rimozione degli zeri iniziali, del suffisso `,00` e degli spazi esterni, la conservazione degli spazi interni e la conversione in `NULL` di campi vuoti, soli spazi e soli zeri. Confrontano il risultato con NCF presente e assente. I limiti di 32 e 33 unità UTF-16 vengono verificati dopo la normalizzazione anche con un carattere supplementare. Un superamento alla seconda riga dati blocca la scrittura.

## P1.03 – Intestazione e codifica

Le 22 prove aggiuntive e l’aggiornamento della regola sulle colonne extra verificano l’intestazione esatta con e senza delimitatore terminale, il riordino per nome, la riservatezza della diagnosi e l’invalidazione di una lettura precedente. I testi sintetici comprendono virgolette, accenti, tabulazioni, spazi non separabili e punteggiatura. I test coprono caratteri UTF-8 completi e troncati da due a quattro byte e l’ambiguità dei byte senza BOM compatibili anche con Windows-1252.

## Verifiche di integrazione

In un database SQL Server di collaudo isolato, con dati esclusivamente sintetici:

| Scenario | Risultato atteso |
|---|---|
| CSV privo di dati con UTENTI già popolata | Nessuna cancellazione e nessuna registrazione del lotto |
| Record non conforme dopo uno o più record validi | Nessuna modifica alle due tabelle |
| Parametri INI di codifica o terminatore assenti/non validi | Nessuna importazione |
| Terminatore obbligatorio mancante o byte non compatibili con la codifica dichiarata | Nessuna modifica alle due tabelle |
| Snapshot sintetico Windows-1252 con terminatore, accenti e virgolette | Valori conservati correttamente e cardinalità coerente |
| Soglia configurata e riduzione superiore al limite | Transazione annullata prima del DELETE |
| Soglia configurata e riduzione uguale al limite | Caricamento ammesso, se gli altri controlli riescono |
| Soglia omessa e CSV valido | Controllo percentuale disabilitato; gli altri controlli rimangono obbligatori |
| Primo snapshot con storico e UTENTI entrambi vuoti | Caricamento ammesso con soglia configurata |
| Nessuno storico ma UTENTI popolata, con soglia configurata | Aggiornamento bloccato |
| Ultimo lotto con cardinalità NULL o 0, con soglia configurata | Aggiornamento bloccato |
| Errore nella query di cardinalità, con soglia configurata | Rollback prima del DELETE |

Verificare lo stato di entrambe le tabelle prima e dopo ciascun caso negativo. Non eseguire questi test con le credenziali o i flussi di produzione.

## P0.07 – Contatori del parser

Tre prove verificano che i conteggi escludano intestazione e righe bianche, che il primo scarto lasci visibili i conteggi pur invalidando la tabella e che una nuova lettura con BOM incompatibile azzeri i contatori precedenti.
