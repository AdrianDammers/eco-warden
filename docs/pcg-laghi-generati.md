# Laghi generati dal terreno

Questo documento spiega come Eco-Warden genera i laghi. Fino al 9 dicembre 2026 i laghi erano scritti a mano nel codice. Ora il generatore li cerca nella forma del terreno. Il testo è pensato come base per la relazione finale: c'è il problema di partenza, il metodo passo per passo, i parametri, le verifiche e i limiti. [Implementazione C#](../Assets/Editor/ForestTerrainGenerator.Water.cs)

## 1. Il problema di partenza

Il generatore usava una lista fissa di tre laghi in `ForestTerrainGenerator.Water.cs`. Per ognuno erano scritti nel codice il centro, i due raggi dell'ellisse, il livello dell'acqua e la quota del fondo:

| Lago | Centro (x, z) | Raggi | Livello | Fondo |
|---|---|---|---|---|
| 1 | (−73, −65) | 51 × 36 m | 8 m | 2,5 m |
| 2 | (−145, 83) | 43 × 49 m | 10,5 m | 3,3 m |
| 3 | (146, 19) | 49 × 34 m | 10,5 m | 3,9 m |

Il rumore di Perlin cambiava solo un po' la forma delle rive, di circa il 14% della distanza. Il seme invece era una costante, `2026`. Anche cambiandolo, colline e valle sarebbero cambiate, ma i laghi sarebbero rimasti negli stessi posti e con la stessa grandezza.

Durante il colloquio la prof ha fatto notare proprio questo: i laghi non erano generati, erano messi lì a mano. In un sistema procedurale tutti gli elementi del paesaggio dovrebbero venire dalle stesse regole e dallo stesso seme.

## 2. Obiettivo

- I laghi devono **dipendere dal terreno**: si mettono dove l'acqua si raccoglierebbe davvero, cioè nelle conche.
- Devono **cambiare con il seme**: seme diverso, laghi diversi. Lo stesso seme deve dare sempre lo stesso risultato.
- Devono restare **nella parte giocabile**: nella valle, fuori dalla radura del campo, non sui pendii ripidi.
- **L'acqua non deve uscire** dalla conca e la riva non deve avere bordi tagliati.
- **Il resto del sistema non deve cambiare**: scavo delle rive, superficie dell'acqua, texture, vegetazione, NavMesh e movimento del giocatore funzionavano già e dovevano continuare a funzionare.

## 3. Alternative considerate

**A. Riempire le conche naturali.** Si prende il terreno generato e si riempie d'acqua ogni conca fino al punto in cui l'acqua traboccherebbe. Di solito si fa con un algoritmo di tipo *priority-flood*. È il metodo più vicino alla realtà, ma l'abbiamo scartato per due motivi:
- la valle centrale è già una grande conca, quindi il risultato sarebbe stato o un unico lago enorme o tante pozzanghere, ed era difficile da controllare;
- i laghi avrebbero avuto forme qualsiasi, e tutto il codice che oggi lavora con ellissi andava rifatto: acqua, guado, NavMesh e movimento del giocatore.

**B. Posizioni casuali con il seme.** Si scelgono N punti a caso nella valle. È semplice, ma il lago non ha nessun rapporto con il terreno: può finire su una collina e bisogna scavare molto.

**C. Ricerca guidata dal terreno (quella scelta).** Il generatore analizza il terreno prima dello scavo, dà un punteggio a ogni possibile posizione e sceglie le migliori. I laghi restano ellissi, così si riusa il codice esistente, ma la posizione e il livello dell'acqua vengono dal terreno.

## 4. Il metodo passo per passo

La generazione ora segue quest'ordine:
1. il seme del pannello imposta tutti i passaggi casuali;
2. si calcola l'offset del rumore;
3. **si cercano i laghi** sul terreno non ancora scavato;
4. si costruisce la mappa delle altezze e si scavano i laghi trovati;
5. seguono texture, vegetazione, superficie dell'acqua e NavMesh, come prima.

### 4.1 Il terreno prima dello scavo

Per valutare una posizione serve l'altezza del terreno **prima** che i laghi vengano scavati. Il calcolo dell'altezza è stato diviso in due parti:
- `LandElevation(p)`: la quota naturale nel punto, cioè il rumore di Perlin a tre ottave rimappato dalla curva delle altezze e scalato dal rilievo della valle;
- `GetElevation(p)`: la stessa quota con i laghi scavati, cioè `CarveLakes(LandElevation(p))`.

$$
h_{land}(p)=9+\bigl(r_v+(r_o-r_v)\cdot\mathrm{smoothstep}(R_v,R_e,|p|)\bigr)\,C(n(p))
$$

Qui $n(p)$ è il rumore frattale, $C$ la curva delle altezze, $r_v=24$ m il rilievo della valle, $r_o=200$ m quello dei bordi, $R_v=145$ m l'inizio della salita e $R_e=300$ m la fine.

### 4.2 Dove si cerca: l'anello della valle

I centri candidati sono i punti di una griglia con passo di 6 m. Un candidato è valido solo se:
- **non è troppo lontano**: la distanza dal centro della mappa non supera il limite esterno
  $$R_{max}=R_v+0.25\,(R_e-R_v)=145+0.25\cdot155\approx184\text{ m}$$
  cioè la valle più un quarto della zona di salita, dove il terreno è ancora abbastanza dolce;
- **non tocca la radura del campo**: tutta l'acqua possibile del lago resta ad almeno 55 m dal centro, la stessa distanza della radura senza vegetazione:
  $$|c|-1.24\cdot\max(r_x,r_z)\ge55\text{ m}$$
  Qui 1,24 è il fattore `InlandWater.Footprint`, la distanza ellittica massima a cui può arrivare l'acqua.
- **non tocca un lago già scelto**: tra due laghi restano almeno 30 m di terra asciutta:
  $$|c_a-c_b|\ge1.24\,(\max r_a+\max r_b)+30\text{ m}$$

I limiti dipendono dai parametri della valle. Se nel pannello si cambia la grandezza della valle, la zona dei laghi si sposta con lei.

### 4.3 Grandezza e profondità

Prima di cercare la posizione, ogni lago riceve dal seme:
- due raggi $r_x, r_z$, scelti a caso tra **34 e 52 m** e modificabili dal pannello;
- una profondità $D$ tra **4,5 e 7,5 m**.

I laghi sono ellissi allineate agli assi, come prima.

### 4.4 Il punteggio di una posizione

Per ogni candidato $c$ si misurano due cose sul terreno non scavato.

**Il centro del lago:** la media della quota in 5 punti, cioè il centro più 4 punti a 0,35 volte i raggi lungo gli assi:
$$
h_{mid}=\tfrac15\sum_{k=0}^{4}h_{land}(c+s_k)
$$

**Il bordo:** 24 direzioni attorno all'ellisse, ognuna campionata a 1,1, 1,3 e 1,5 volte i raggi, per un totale di 72 punti. Da questi punti si ricavano:
- $h_{low}$, il punto più basso del bordo;
- $h_{high}$, il punto più alto del bordo;
- $\bar h_{rim}$, la media.

Da queste misure si calcolano due valori:
- **conca** $= \bar h_{rim}-h_{mid}$: è positiva se il centro è più basso del bordo, cioè in una conca naturale;
- **irregolarità** $= h_{high}-h_{low}$: è grande se il bordo è molto più alto da un lato, cioè su un pendio.

$$
\text{punteggio}=\text{conca}-0.35\cdot\text{irregolarità}+1.5\,u,\qquad u\sim U[0,1)
$$

- I candidati con irregolarità **oltre 16 m** vengono scartati, perché un lago lì sembrerebbe trattenuto da una diga.
- Il termine casuale $1.5\,u$ viene dal seme. Serve a scegliere tra posizioni quasi equivalenti, così semi diversi danno disposizioni diverse anche su terreni simili.

### 4.5 La scelta dei laghi

I laghi vengono scelti uno alla volta. Per ognuno si prende il candidato valido con il punteggio più alto e si aggiunge alla lista. Il lago successivo deve rispettare la distanza da quelli già scelti. Se a un certo punto non resta nessuna posizione valida, il generatore si ferma con meno laghi e lo segnala nella console.

### 4.6 Il livello dell'acqua

Il livello si mette **2 m sotto il punto più basso del bordo**, ma mai sotto la quota base dell'acqua, che è 8 m:
$$
L=\max\bigl(8,\;h_{low}-2\bigr),\qquad \text{fondo}=L-D
$$

**Perché proprio 2 m.** La riva viene scavata con una sfumatura:
$$
h=\text{fondo}+k(d)\,(h_{land}-\text{fondo}),\qquad k(d)=\mathrm{smoothstep}(0.54,1.38,d+0.14(P-0.5))
$$
Al limite dell'acqua, $d=1.24$, e nel caso peggiore della variazione delle rive si ha $k\approx0.84$. Perché la riva stia sopra il livello dell'acqua serve:
$$
h_{low}-L\ge D\,\frac{1-k}{k}\approx7.5\cdot0.185\approx1.4\text{ m}
$$
Con 2 m c'è margine anche per il lago più profondo. Se il margine fosse più piccolo, in alcuni punti l'acqua arriverebbe fino al limite dell'ellisse e si vedrebbe un bordo tagliato dritto.

Il livello cambia da lago a lago: un lago in una conca più alta, vicino alla salita, ha l'acqua più in alto. Per questi laghi "sopraelevati" lo scavo esistente crea già una sponda attorno all'acqua.

## 5. Collegamento con il resto del generatore

La lista dei laghi trovati sostituisce la vecchia lista fissa, e tutti i passaggi successivi la leggono come prima:

| Passaggio | Come usa i laghi |
|---|---|
| Scavo (`CarveLakes`) | abbassa il terreno verso il fondo con rive irregolari |
| Texture (`NearWater`, `WaterLevelAt`) | riva sabbiosa e prato umido vicino all'acqua |
| Vegetazione (`IsOpenLakeBank`, `WaterLevelAt`) | niente alberi in acqua né sulle sponde aperte |
| Superficie dell'acqua (`BuildWaterMesh`) | una mesh per lago al suo livello, colorata in base alla profondità |
| NavMesh (`BakeNavigation`) | esclude l'acqua più profonda di 0,45 m, oltre cui non si può guadare |
| Gioco (`InlandWater.basins`) | il giocatore non entra in acqua profonda |

Ci sono altre tre modifiche collegate:
- **Seme nelle impostazioni.** Prima il seme era una costante, ora è un parametro con valore predefinito 2026. Rilievo, laghi, texture e vegetazione derivano tutti da lui.
- **Animali fuori dall'acqua.** Visto che i laghi si spostano, un animale messo a mano nella scena potrebbe trovarsi in acqua. Il generatore lo sposta sulla riva, nella stessa direzione rispetto al centro del lago.
- **Nessun lago.** Con 0 laghi il generatore funziona e la mesh dell'acqua resta vuota.

## 6. Il pannello PCG

In **Eco-Warden → PCG Settings**:
- **Seed:** cambia tutto il paesaggio. Lo stesso seme dà sempre lo stesso risultato.
- **Lakes → Count:** da 0 a 5 laghi.
- **Lakes → Radius:** l'intervallo di grandezza dei raggi, da 15 a 70 m.

**Update Preview** mostra il risultato senza toccare la scena. **Save Terrain to Scene** lo salva.

## 7. Risultati

Con il seme 2026 colline e valle sono identiche a prima, perché il rumore usa lo stesso offset. Cambiano solo i laghi:

| Lago | Centro (x, z) | Distanza dal centro | Raggi | Livello |
|---|---|---|---|---|
| 1 | (−135,5, −69,5) | 152 m | 50,0 × 39,0 m | 11,0 m |
| 2 | (110,5, −87,5) | 141 m | 35,4 × 46,5 m | 9,5 m |
| 3 | (−117,5, 86,5) | 146 m | 47,3 × 40,4 m | 13,8 m |

Con altri semi i laghi cambiano posto, grandezza e livello:

| Seme | Laghi (centro → distanza, livello) |
|---|---|
| 7 | (−106, −106) → 149 m, 9,3 m · (117, 39) → 123 m, 11,6 m · (−172, 63) → 183 m, 14,4 m |
| 42 | (−4, 105) → 105 m, 8,9 m · (−160, −40) → 164 m, 12,0 m · (135, 87) → 160 m, 10,8 m |
| 1234 | (−46, 117) → 125 m, 15,2 m · (−130, −10) → 130 m, 10,9 m · (51, −124) → 133 m, 12,4 m |

Immagini, nella cartella `Art/PCG/`:
- `lakes_four_seeds_top.png`: vista dall'alto dei semi 2026, 7, 42 e 1234;
- `lakes_four_seeds_view.png`: un lago per seme visto dal lato del campo;
- `lakes_seed_<seme>_top.png`: le viste dall'alto singole.

## 8. Verifiche

Tutte del 9 dicembre 2026:
- **Anteprime con 4 semi**, fatte in Unity senza toccare la scena. In tutti i casi i laghi stanno nel prato della valle, fuori dalla radura del campo e lontani dai pendii, e l'acqua resta dentro le rive senza bordi tagliati.
- **Rigenerazione della scena con il seme 2026.** Il generatore ha creato 3 laghi e ha verificato che il NavMesh colleghi tutti e 12 gli animali della scena.
- **Controllo nell'editor**, fatto da Simone dopo la rigenerazione.

## 9. Limiti e possibili sviluppi

- **Forma.** I laghi sono ellissi allineate agli assi, con rive solo un po' irregolari. Per forme più libere bisognerebbe cambiare anche come la superficie dell'acqua viene ritagliata.
- **Preferenza per il bordo della valle.** Il punteggio "conca" favorisce le posizioni ai piedi della salita, dove un lato del bordo è più alto. Il risultato è realistico, perché i laghi si formano spesso ai piedi dei rilievi, ma i laghi tendono a stare a 120–180 m dal centro.
- **Scelta uno alla volta.** Ogni lago prende il posto migliore rimasto. Non è la disposizione migliore in assoluto per tutti i laghi insieme, ma è semplice, veloce e prevedibile.
- **Possibile sviluppo:** usare le stesse misure, cioè conca, quota e pendenza, anche per decidere dove compaiono e dove vanno gli animali.

## 10. File modificati

- `Assets/Editor/ForestTerrainGenerator.Water.cs`: la ricerca (`PlaceLakes`, `RateLakeSite`, `Overlaps`) al posto della lista fissa.
- `Assets/Editor/ForestTerrainGenerator.cs`:
  - seme dalle impostazioni;
  - quota prima dello scavo (`LandElevation`);
  - animali spostati fuori dai laghi (`MoveOutOfLakes`).
- `Assets/Editor/ForestTerrainSettings.cs`: nuovi parametri `seed`, `lakeCount`, `lakeMinRadius`, `lakeMaxRadius`.
- `Assets/Editor/ForestTerrainWindow.cs`: campi Seed e Lakes nel pannello.
- `Assets/Scenes/SampleScene*`: scena, terreno, NavMesh e acqua rigenerati con il seme 2026.

## 11. Testo breve per la relazione (in inglese)

> In the first version of the generator the three lakes were hard-coded: their centres, radii and water levels were fixed in the code, so changing the seed changed the hills but not the lakes. We replaced this list with a terrain-driven search. Before carving, the generator evaluates candidate lake centres on a 6 m grid inside the playable valley ring, outside the 55 m camp clearing. For each candidate it compares the height of the would-be lake centre with 72 samples along its rim. Lower centres, i.e. natural hollows, score higher; uneven rims, i.e. slopes, score lower, and rims varying by more than 16 m are rejected. A small seeded random term breaks ties. Lakes are picked greedily with at least 30 m of dry land between them, and each water level is set 2 m below the lowest point of its rim, which guarantees that the carved bank always contains the water. Lake count and size range are exposed in the PCG panel. The rest of the pipeline (bank carving, water mesh, shore textures, vegetation and NavMesh exclusion) consumes the generated list unchanged, so different seeds now produce different, terrain-consistent lake layouts.
