# P1.06 · Verbale di collaudo integrato della Fase 2

**20 dicembre 2026 · Fase 2 chiusa con [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.7).**

La candidata ha superato **689 prove su 689**. Il responsabile del progetto ha confermato il completamento con successo del collaudo nell’ambiente operativo. La [scheda operativa](Riscontro-operativo.md) resta disponibile per ripetere le verifiche.

## Candidata

| Riferimento | Riscontro |
|---|---|
| Commit di `main` | [`57f760be0a2641a5d43ba9f14cda8cc570b55da9`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/57f760be0a2641a5d43ba9f14cda8cc570b55da9) |
| Compilazione | [Build Windows n. 58](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50521108488) del 19 dicembre, configurazione Release, .NET Framework 4.8 |
| Integrazione | [SQL Server 2022 Express](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50654187812) del 20 dicembre, motore 16.0.1000.6, compatibilità 160 |
| Archivio | [ETL.TariUtentiSepi-net48-Release-58-1.zip](https://github.com/andreasbrana/ETL.TariUtentiSepi/actions/runs/50521108488/artifacts/17323445800) · 72.027 byte · conservazione prevista fino al 18 gennaio 2027 |
| SHA-256 dello ZIP | `9da2dc8379a02b785ff55cb2187b0b40c8d1316066dad924fe57b302e22287cb` |
| SHA-256 dell’eseguibile | `19bc3c91fdbad995e2df41954ebc032ef6da7d3dead2bb994dc2f4f8c7c0abac` |

La [PR #21](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/21) è confluita in `main` con [`e23debb`](https://github.com/andreasbrana/ETL.TariUtentiSepi/commit/e23debb8d8de6c2f7ebf6ee28334cea3759ce074). Il [solo cambiamento successivo](https://github.com/andreasbrana/ETL.TariUtentiSepi/compare/e23debb8d8de6c2f7ebf6ee28334cea3759ce074...57f760be0a2641a5d43ba9f14cda8cc570b55da9) corregge la descrizione dello schema in `CreazioneSchema.sql`. Per includere anche quel DDL, entrambi i risultati riportati sopra si riferiscono a `57f760b`.

L’impronta dell’archivio scaricato coincide con quella di GitHub. I sei file hanno superato la verifica di integrità dello ZIP. `SOURCE.txt` identifica il commit candidato. Eseguibile, configurazione .NET, simboli, licenza e script DPAPI sono identici byte per byte a quelli della build n. 57. Il pacchetto non contiene INI operativo, credenziali, CSV o log.

## Risultati

| Suite | Prove superate | Evidenza |
|---|---:|---|
| [Parser e cardinalità](../P0.03/) | 230/230 | Tracciato, codifica, date, numeri e identificativi |
| [Esiti del processo](../P0.04/) | 137/137 | Codici di uscita, log, errori e recupero |
| [Integrazione SQL](../P0.04-bis/) con `-a` | 161/161 | Modalità manuale |
| [Integrazione SQL](../P0.04-bis/) con `-a -p` | 161/161 | Modalità pianificata su runner GitHub |
| **Totale** | **689/689** | **Nessun caso fallito** |

La build verifica anche la protezione DPAPI `CurrentUser` e il rifiuto della sovrascrittura. In un controllo separato le 137 prove degli esiti sono riuscite anche con il binario estratto dallo ZIP sotto Mono. Il totale esclude le ripetizioni e le verifiche accessorie.

### Copertura delle modifiche

Ogni colonna conta scenari SQL superati. Una prova negativa passa se l’ETL rifiuta l’operazione prevista e lo stato delle tabelle è quello atteso. Una prova con due processi conta una volta.

| Intervento integrato | `-a` | `-a -p` | Riscontro principale |
|---|---:|---:|---|
| [Regressioni P0](../P0.04-bis/README.md#criteri-di-accettazione) | 86 | 86 | Sostituzione atomica, registro, esito del commit, consegna, tipizzazione e migrazioni |
| [P1.01 · #16](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/16) | 15 | 15 | Attese limitate, rollback, rilancio e misure dei volumi |
| [P1.01-bis · #17](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/17) | 4 | 4 | Rifiuto di barre e date impossibili. Accettazione di `gg-MM-aaaa` |
| [P1.02 · #18](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/18) | 5 | 5 | Errori concatenati e distinzione fra rollback incerto e commit confermato |
| [P1.03 · #19](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/19) | 21 | 21 | Esattamente 30 colonne, controllo della codifica, file parziali e manifest tardivo |
| [P1.04 · #20](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/20) | 16 | 16 | Interruzione nel secondo batch, subentro o timeout, duplicati e lotti superati |
| [P1.05 · #21](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/21) | 14 | 14 | Rinnovo DPAPI, Windows, TLS e ripristino dei permessi tramite il ruolo ETL |
| **Totale per modalità** | **161** | **161** | **322 scenari complessivi** |

## Tempi della candidata

La [prova di volume](../P0.04-bis/TimeoutSql.cs) sostituisce uno snapshot della stessa dimensione con dati sintetici Windows-1252 di circa 220 byte per riga. Ogni riga della tabella riporta una singola esecuzione su Windows Server 2022 con SQL locale.

| Righe | Modalità | Preparazione (ms) | Copia (ms) | Totale (ms) |
|---:|---|---:|---:|---:|
| 66.820 | `-a` | 878 | 1257 | 2947 |
| 66.820 | `-a -p` | 892 | 1259 | 2953 |
| 100.000 | `-a` | 614 | 1394 | 3178 |
| 100.000 | `-a -p` | 635 | 1427 | 3219 |

I massimi osservati sono 892 ms per la preparazione e 1427 ms per la copia, entro i limiti predefiniti di 60 e 120 secondi. Il tempo totale include anche lettura, validazione e riconciliazione. Per valutare il margine dello scheduler occorrono il limite configurato e i tempi rilevati sulla rete operativa.

## Anomalie risolte e recupero

L’ETL applica ora timeout finiti alla preparazione e alla copia, accetta le date nel formato osservato e rifiuta colonne aggiuntive e sequenze UTF-8 incomplete.

Durante lo sviluppo dei test sono emerse anche anomalie di sincronizzazione e di passaggio delle credenziali tra processi. Il test di concorrenza controlla ora le stesse sessioni SQL prima e durante la copia. La prova DPAPI avvia uno script da file per rispettare il limite della riga di comando Windows e conserva i caratteri accentati nel trasferimento della credenziale sintetica.

- **Copia interrotta.** Il timeout indotto nel secondo batch annulla anche il primo. Il rilancio pubblica una volta e il duplicato non scrive. Con due processi in concorrenza, il secondo subentra o esaurisce l’attesa di 10 s. In quest’ultimo caso il confronto integrale di entrambe le tabelle precede il rilancio.
- **Esito incerto.** Un rollback senza conferma produce `caricate=incerto` e `recupero=Verificare`. Se il log fallisce dopo un commit confermato, lo standard error indica `NonRipetere`. Il codice `1` da solo non autorizza il rilancio.
- **Credenziali e privilegi.** In entrambe le modalità i sette rifiuti previsti per P1.05 lasciano le tabelle invariate. Dopo la correzione, la registrazione verifica metodo di autenticazione, identità e privilegi effettivi. Le prove usano account temporanei.

## Decisione di chiusura

Il 20 dicembre 2026 il responsabile del progetto ha confermato l’esito positivo del collaudo operativo e autorizzato la chiusura di P1. La conferma è complessiva. I tempi riportati in questo verbale provengono esclusivamente da GitHub Actions. Non sono stati comunicati tempi puntuali della rete operativa, limite dello scheduler o dettagli dei singoli tentativi di recupero.

**Decisione.** Consolidare [`v1.1.0-alpha.7`](https://github.com/andreasbrana/ETL.TariUtentiSepi/releases/tag/v1.1.0-alpha.7) sul merge della [PR #22](https://github.com/andreasbrana/ETL.TariUtentiSepi/pull/22). La PR aggiorna soltanto la documentazione della candidata `57f760b`. Restano invariati codice applicativo, DDL, test e workflow. Il tag chiude la Fase 2. Gli interventi architetturali e tecnologici restano separati.

Resta il limite documentato di [`solo_csv`](../../README.md#123-consegna-del-csv-p008). Senza un riscontro indipendente all’origine, un file stabile troncato dopo una riga completa può superare i controlli. La formalizzazione del tracciato e della consegna con SEPi resta aperta.
