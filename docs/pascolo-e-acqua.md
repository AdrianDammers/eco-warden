# Animali che mangiano l'erba e bevono ai laghi

Questo documento spiega come in Eco-Warden gli animali hanno fame e sete, brucano l'erba del terreno e vanno a bere ai laghi. È il secondo collegamento tra l'ambiente generato e gli animali, dopo lo [spawn per habitat](spawn-per-habitat.md). Come gli altri documenti, è pensato come base per la relazione. [Fame e sete](../Assets/Scripts/AnimalNeeds.cs) · [Erba](../Assets/Scripts/GrassField.cs) · [Macchina a stati](../Assets/Scripts/AnimalFSM.cs)

## 1. Il problema di partenza

La macchina a stati degli animali di Theo (`AnimalFSM.cs`) aveva tre stati:
- **Wander:** l'animale va ogni 5 secondi verso un punto a caso entro 10 m;
- **Flee:** scappa dal giocatore quando lo vede o sente uno sparo;
- **Sick:** è malato e si muove appena.

L'ambiente non contava: l'erba era solo decorazione e i laghi solo ostacoli. Durante il colloquio la prof ha suggerito di far mangiare l'erba agli animali, così l'ambiente entra nel loro comportamento.

## 2. Obiettivo

- **Erbivori con fame e sete.** Quando hanno fame vanno dove l'erba è fitta e brucano. Quando hanno sete vanno sulla riva di un lago e bevono.
- **L'erba mangiata sparisce e ricresce**, così il segno del passaggio degli animali si vede.
- **La testa si abbassa** mentre mangiano o bevono.
- **Il giocatore ha sempre la precedenza:** se un animale lo vede o sente uno sparo, smette subito e scappa.
- **Modifiche minime al codice di Theo:** la logica sta in due script nuovi, la macchina a stati riceve solo due stati in più.

## 3. Chi mangia e chi beve

Due campi nuovi nella scheda di ogni specie (`AnimalData`): `grazes`, cioè bruca, e `drinks`, cioè beve. Si cambiano dall'Inspector.

| Specie | Bruca | Beve |
|---|---|---|
| Cervo, alce, cavallo, pollo | sì | sì |
| Tigre | no, è carnivora | sì |

Il pollo becca invece di brucare, ma nel gioco il comportamento è lo stesso.

## 4. Fame e sete

Fame e sete vanno da 0, cioè sazio, a 1, cioè "vado a cercare". Crescono col tempo:
- **la fame** arriva a 1 in circa 90 secondi;
- **la sete** in circa 150 secondi.

Ogni animale parte con valori a caso tra 0 e 0,7, e i suoi tempi variano del ±20%. Così non vanno tutti a mangiare nello stesso momento.

## 5. Le due nuove fasi nella macchina a stati

```
Wander ──fame o sete──▶ Graze / Drink ──sazio──▶ Wander
   ▲                         │
   └──── Flee ◀──vede il giocatore o sente uno sparo
Sick: non mangia e non beve
```

1. **Scelta.** In Wander, se fame o sete sono arrivate a 1, l'animale sceglie il bisogno più forte. Se per quello non trova un posto, prova l'altro. Se non trova niente, riprova dopo 10 secondi.
2. **Cammino.** Va verso il posto al passo, alla velocità di Wander.
   - Se si blocca, per esempio su una riva ripida o con un altro animale in mezzo, e il posto è a meno di 3 m, mangia o beve lì.
   - Se è più lontano rinuncia, come anche dopo 60 secondi senza arrivare.
3. **Pasto.** Abbassa la testa e mangia o beve finché è sazio. Come rete di sicurezza, un pasto non dura mai più di 30 secondi.
4. **Interruzione.** La macchina a stati controlla sempre prima se l'animale vede il giocatore o sente uno sparo. In quel caso passa a Flee, il pasto finisce e la testa si rialza.

## 6. Brucare: l'erba come risorsa

Il terreno salva l'erba in **celle da 1,5 m**: 512 × 512 celle sulla mappa di 768 m. Ogni cella ha da 0 a 4 ciuffi per ciascuno dei due tipi d'erba, creati dal generatore. Fiori, funghi e felci non si mangiano. A inizio partita ci sono 70.599 ciuffi.

`GrassField` gestisce l'erba mentre si gioca:
- **Dove andare.** Prova 30 punti a caso entro 20 m e sceglie quello con più ciuffi nelle 3 × 3 celle attorno. Il punto deve essere camminabile e avere almeno 4 ciuffi. Se entro 20 m non c'è niente, cerca entro 40 m.
- **Il morso.** Ogni 1,5 secondi l'animale toglie un ciuffo da ogni cella con erba nelle 3 × 3 attorno alla testa. Ogni ciuffo mangiato toglie 0,08 di fame.
- **La macchia successiva.** Quando la macchia è finita e l'animale ha ancora fame, cerca la prossima entro 8 m e fa qualche passo. È il movimento tipico di un animale al pascolo.
- **La ricrescita.** Ogni ciuffo mangiato ricresce dopo 30 secondi, uno alla volta. Una cella con 4 ciuffi torna com'era in circa 2 minuti.

**Una copia del terreno.** Il gioco cambia una copia dei dati del terreno, creata all'avvio. Nell'editor, cambiare i dati originali vorrebbe dire modificare il file del terreno nel progetto ogni volta che si gioca.

**Dal 10 dicembre 2026** l'animale non prende più la macchia con più erba, ma tra quelle abbastanza fitte sceglie la più adatta alla sua specie. Così il pascolo non lo porta fuori dalla sua zona. Il motivo è in `spawn-per-habitat.md`, capitolo 10.

## 7. Bere: trovare la riva

I laghi sono le ellissi generate dal generatore (`InlandWater.basins`). Per ogni lago entro 80 m l'animale cerca il punto della riva verso di sé:
1. parte dall'interno del lago, lungo la linea che va dal centro all'animale;
2. va verso l'esterno a piccoli passi, fino al primo punto in cui l'acqua è profonda al massimo 20 cm ed è camminabile. Il NavMesh esclude solo l'acqua più profonda di 45 cm, quindi l'animale può fermarsi proprio sul bordo;
3. tra i laghi possibili tiene il più vicino.

Mentre beve si gira verso il centro del lago e abbassa la testa fino alla superficie dell'acqua, non fino al fondo. La sete scende a zero in 6 secondi a testa bassa.

Gli animali lontani più di 80 m da ogni lago non vanno a bere: per esempio i polli vicino al campo. Così le specie restano nelle loro zone e non attraversano tutta la mappa per bere.

## 8. Abbassare la testa senza animazioni

Nel pacchetto degli animali c'è un'animazione per mangiare solo per il cavallo, e il suo controller non la usa. I file del pacchetto non li modifichiamo, quindi la testa si abbassa via codice, allo stesso modo per tutte le specie:
1. **Le ossa.** Negli erbivori la testa è l'osso `scull`. Nella tigre, che ha uno scheletro diverso, è l'osso che porta la mascella (`jaw`). La radice del collo si trova salendo dalla testa finché l'osso sopra ha un solo figlio: per esempio, nel cervo `spine.006`, attaccato al busto da cui partono le zampe davanti.
2. **L'angolo.** Dopo l'animazione, a ogni fotogramma, si calcola l'angolo di cui ruotare il collo attorno alla sua radice. L'angolo porta la testa a un'altezza dal suolo pari al 30% dell'altezza della radice del collo. Così va bene sia per il cavallo sia per il pollo. Il collo però non punta mai più di 60° sotto l'orizzontale: l'alce ha un collo corto e quasi orizzontale, e senza questo limite la testa finiva ripiegata verso le zampe.
3. **La rotazione.** Si ruota il collo attorno all'asse destro dell'animale, con una transizione morbida in circa mezzo secondo all'andata e al ritorno.

Se l'animazione non scrive la posa in un fotogramma, per esempio quando l'animale è fuori dallo schermo, si riparte dall'ultima posa animata. Così la rotazione non si somma fotogramma dopo fotogramma.

## 9. Risultati

Tutte le prove sono del 9 dicembre 2026, con build di sviluppo e script di test poi tolti.

### Prime due partite

Il test:
- rende affamati tutti i 25 erbivori;
- rende assetati gli animali che hanno un lago a meno di 60 m, cioè 10 nella prima partita e 8 nella seconda;
- poi lascia andare il gioco per 100 secondi a velocità 4×.

I file sono in `Art/Needs/needs_check_run*.txt`.

| | Partita 1 | Partita 2 |
|---|---|---|
| Erbivori sani che hanno brucato | 15 su 17 | 19 su 19 |
| Animali malati, che non mangiano per scelta | 9 | 7 |
| Animali assetati che hanno bevuto | 9 su 10 | 7 su 8 |
| Ciuffi mangiati | 124 | 137 |
| Tigri che hanno brucato | 0 | 0 |
| Acqua più profonda raggiunta da un animale | 0,00 m | 0,00 m |
| Ciuffi ricresciuti in 70 s senza fame | 90 | 146 |

### Prova completa, dopo le correzioni del capitolo 10

Il file è `Art/Needs/full_check.txt`.

- **Ogni specie:** cervo, cavallo, pollo e alce brucano; tigre, cavallo e alce bevono. Dopo 1,5 secondi chi beve è girato verso il centro del lago, entro 2°.
- **L'erba sparisce davvero:** una macchia è passata da 3 ciuffi a 0 durante il pasto. Il confronto è in `Art/Needs/grass_before_after.png`.
- **Fluidità**, con una finestra di 1280 × 720 su questo Mac:
  - 95 fotogrammi al secondo senza nessuno che mangia;
  - 96 con 4 animali che mangiano;
  - un solo fotogramma sopra i 50 ms in 10 secondi.
- **10 minuti di gioco a velocità 4×:**
  - 269 pasti;
  - il pasto più lungo, contando anche gli spostamenti tra una macchia e l'altra, è durato 100 secondi;
  - l'erba non è mai scesa sotto il 99,4% di quella iniziale;
  - nessun animale è entrato in acqua alta, e ci sono ancora tutti e 30 gli animali.
- **Il resto del gioco non è cambiato:** guida, caccia, punteggio, tramonto e riepilogo funzionano. Un animale colpito mentre mangia muore e smette di mangiare.
- **Nessuna eccezione nel log.**

**Immagini in `Art/Needs/`:**
- `graze_deer.png`, `graze_horse.png`, `graze_chicken.png`, `graze_moose.png`: le specie mentre brucano;
- `drink_tiger.png`, `drink_horse.png`, `drink_moose.png`: le specie mentre bevono.

**Non verificato:** il gioco nell'editor in Play mode. Ho provato solo le build.

## 10. Problemi incontrati

- **Animali bloccati sulla riva.** Nella prima versione un cavallo ha passato 220 secondi a cercare di bere: non arrivava mai al punto e ci riprovava di continuo. Ora, se in 3 secondi non si avvicina di almeno 30 cm, beve lì quando il punto è a meno di 3 m, altrimenti rinuncia.
- **Troppa fame.** Con 0,04 di fame per ciuffo gli animali restavano affamati a lungo e passavano da una macchia all'altra. Con 0,08 un pasto finisce in 15–20 ciuffi, cioè circa 10 morsi.
- **Nessuna erba vicino.** Un alce nel bosco vicino al lago non trovava erba entro 20 m. Ora la ricerca si allarga a 40 m.
- **La tigre non smetteva mai di bere.** La tigre non ha l'osso `scull`, quindi la testa non si abbassava mai. E la sete scende solo a testa bassa, così una tigre è rimasta 533 secondi sulla riva. Ora la testa della tigre si trova dalla mascella, la testa si abbassa anche senza ossa del collo, e c'è il limite di 30 secondi per pasto.
- **Chi beve non arrivava all'acqua.** Il cavallo si fermava a 2–3 m dall'acqua e abbassava la testa sull'erba. Ora il punto di arrivo è sul bordo, anche nell'acqua bassa, e la testa scende fino alla superficie dell'acqua.
- **La testa dell'alce ripiegata.** Era il problema del collo corto, risolto con il limite di 60°.

## 11. Limiti e sviluppi

- **La testa si abbassa ruotando il collo in un pezzo solo**, non con un'animazione vera. Da lontano funziona, da vicino il collo è un po' rigido. L'alce, con il collo corto, non arriva del tutto a terra.
- **I gruppi non mangiano insieme:** ogni animale decide da solo.
- **Gli animali lontani più di 80 m da un lago non bevono mai.** La sete resta alta, ma non ha effetti.
- **Fame e sete non hanno conseguenze**, per esempio un animale che si indebolisce. Sono solo un motivo per muoversi.
- **Il prossimo passo** è il punto 3 delle richieste della prof: in Wander scegliere le mete in base all'habitat della specie. Si possono riusare le misure di `HabitatMap`.

## 12. Testo breve per la relazione (in inglese)

> To make the agents interact with the generated environment, herbivores now have hunger and thirst, two needs in [0, 1] that grow over time (about 90 s and 150 s to reach 1, randomised per animal). When a need reaches 1 in the Wander state, the finite state machine moves to one of two new states, Graze or Drink. A GrassField component turns the terrain's grass detail layers, stored in 1.5 m cells with 0–4 tufts each, into a resource: the animal walks to the densest walkable patch within 20 m (40 m if none), takes a bite every 1.5 s that removes one tuft from each cell of the 3 × 3 block under its head, and moves on to the next patch until it is full; eaten tufts grow back one every 30 s, on a runtime copy of the terrain data. For drinking, the animal walks to the closest walkable point at the edge of the nearest generated lake within 80 m (water at most 20 cm deep), turns towards the water and lowers its head to the surface. The neck is bent procedurally from its root so that the head reaches the ground, with the neck kept at most 60° below the horizon, since the asset pack has no eating animations. Seeing the player or hearing a shot still switches the animal to Flee, which ends the meal. In two test runs, 34 of 36 healthy hungry herbivores grazed and 16 of 18 thirsty animals drank. In a further 10-minute run at 4× speed, the animals had 269 meals, the grass never dropped below 99.4% of its starting amount, no animal entered deep water, and the frame rate was unchanged (95 fps).
