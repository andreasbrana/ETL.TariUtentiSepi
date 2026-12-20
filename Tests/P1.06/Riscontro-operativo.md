# P1.06 · Riscontro con l’account di servizio

Questa scheda completa il [verbale di collaudo](README.md). Serve a verificare la candidata `57f760b` nel contesto dell’attività pianificata. Compilarla localmente. Condividere solo gli esiti e le misure aggregate della sezione finale.

## 1. Identificare la candidata

Scaricare la [build Windows n. 58](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50521108488/artifacts/17323445800) e confrontare le impronte con quelle del [verbale](README.md#candidata). Il primo comando PowerShell si esegue nella cartella del download, il secondo nella cartella del binario da verificare. Entrambi leggono i file senza avviare l’ETL.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\ETL.TariUtentiSepi-net48-Release-58-1.zip' |
    Select-Object -ExpandProperty Hash
```

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\ETL.TariUtentiSepi.exe' |
    Select-Object -ExpandProperty Hash
```

Controllare anche il commit in `SOURCE.txt`. Se le impronte differiscono, chiarire la provenienza del pacchetto prima della prova.

## 2. Verificare il contesto

- Controllare localmente l’identità dell’attività, l’eseguibile effettivamente richiamato, gli argomenti `-a -p` e la propagazione del [codice di uscita](../../README.md#132-scheduled-execution). Il marcatore `|P|` prova l’uso di `-p`. L’identità e l’avvio effettivo si verificano nello scheduler.
- Leggere la durata massima nelle impostazioni dell’attività. Annotare anche l’eventuale assenza di limite. L’orario di avvio intorno alle 03:00 non determina la durata disponibile.
- Verificare sotto il profilo del servizio l’accesso al flusso e al log, il metodo di autenticazione scelto, il certificato del server e i [permessi effettivi](../../Database/README.md#p105--verifica-dei-privilegi-effettivi). Per il login SQL verificare il file DPAPI sotto lo stesso profilo. Evitare variazioni di privilegi o della fiducia TLS per simulare guasti.
- Controllare la [consegna](../../README.md#p103--controlli-sulla-consegna). Sono previste 30 colonne e date di occupazione in formato `gg-MM-aaaa`. Con il solo CSV senza manifest verificare `controllo=solo_csv` e l’avviso di garanzie ridotte.

## 3. Confrontare prima e dopo

Usare un lotto autorizzato ancora da acquisire nella finestra concordata. **Il caricamento sostituisce realmente lo snapshot.** Un duplicato da solo non verifica la scrittura. Evitare avvii sovrapposti.

A ETL fermo, prima e dopo l’esecuzione, leggere dal database di destinazione l’ultimo lotto e i conteggi. La query restituisce una riga anche a registro vuoto. Adattare lo schema solo se l’installazione ne usa uno diverso.

```sql
SELECT r.aggiornamento, r.id_esecuzione, r.cardinalita,
       (SELECT COUNT_BIG(*) FROM tari_utenti_sepi.UTENTI) AS righe_snapshot,
       s.lotti_registrati
FROM (
    SELECT MAX(aggiornamento) AS ultimo_lotto, COUNT_BIG(*) AS lotti_registrati
    FROM tari_utenti_sepi.UTENTI_AGGIORNAMENTI
) AS s
LEFT JOIN tari_utenti_sepi.UTENTI_AGGIORNAMENTI AS r
    ON r.aggiornamento = s.ultimo_lotto;
```

1. **Pubblicazione.** Attesi codice `0`, un solo nuovo lotto, GUID uguale a `esecuzione` dell’evento finale e `lette = validate = caricate = cardinalita = righe_snapshot`, con `scartate=0`. Verificare localmente anche la corrispondenza del contenuto con il lotto atteso. Il conteggio da solo non dimostra tale corrispondenza.
2. **Tempi.** Raccogliere `preparazione_ms`, `copia_ms` e `durata_ms` su volumi rappresentativi. Confrontare le prime due misure con i rispettivi [limiti SQL](../../README.md#124-timeout-sql-p101) e la durata effettiva dell’attività con quella consentita dallo scheduler. Considerare il margine per rollback e verifica del commit.
3. **Recupero.** Usare un episodio documentato sulla candidata o una prova autorizzata in ambiente isolato con l’account del servizio. Per esempio, con un lotto sintetico nuovo e una colonna aggiuntiva sono attesi codice `1`, `recupero=Correggere`, zero scritture e tabelle invariate. Correggere la consegna e verificare una sola pubblicazione del lotto, con un nuovo GUID. Non alterare file o dati operativi per provocare errori.
4. **Duplicato.** Se viene riproposto il lotto già acquisito, attendersi codice `0`, `caricate=0`, nessuna nuova registrazione e GUID del lotto pubblicato invariato. Il processo ha un proprio GUID.

Con `recupero=Verificare` sospendere i rilanci e riconciliare il tentativo con entrambe le tabelle. Con `NonRipetere` evitare un nuovo caricamento. Per gli altri casi seguire le [indicazioni di recupero](../../README.md#p102--recupero-dopo-un-errore).

## 4. Sintesi da riportare nel verbale

| Riscontro | Valore da comunicare |
|---|---|
| Candidata e data della prova | Commit, corrispondenza impronta, data |
| Servizio e rete | Profilo confermato, metodo Windows o SQL, TLS e ruolo verificati |
| Scheduler | Avvio effettivo, codice restituito, limite impostato e durata osservata |
| Volume e tempi | Righe, preparazione, copia e totale in ms per ciascun volume |
| Pubblicazione | Corrispondenza GUID, conteggi, snapshot e singola registrazione |
| Recupero | Ambiente, categoria, indicazione ricevuta, stato delle tabelle, esito della correzione |
| Anomalie | Eventuali scostamenti, impatto e decisione |

Omettere nomi di persone e account, indirizzi di rete, percorsi, valori dei record e segreti. Conservare GUID e riscontri puntuali nell’ambiente autorizzato. Escludere CSV, INI, file DPAPI e log integrali dalla PR.
