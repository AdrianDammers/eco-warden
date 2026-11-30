# Texture procedurali del terreno di Eco-Warden

Il generatore assegna a ogni punto cinque pesi per prato, erba d'altura, roccia, riva sabbiosa e prato umido. Bioma, quota e pendenza influenzano i pesi. Il rumore di Perlin rende irregolari le transizioni e crea chiazze coerenti fra punti vicini. Il seed `2026` permette di riprodurre la stessa distribuzione e le stesse texture. [Implementazione C#](../Assets/Editor/ForestTerrainGenerator.Materials.cs)

## Provare e salvare un terreno

In Unity apri **Eco-Warden → Parametri PCG**. Regola scala, ottave, lacunarità, persistenza e curva delle altezze. Premi **Aggiorna anteprima** per esaminare il terreno in 3D nella vista Scena. Con **Chiudi anteprima** torni alla scena di gioco.

In **Vallata e bordi**, regola l’ampiezza del rilievo al centro e ai bordi. **Inizio salita** è il raggio del fondovalle. **Fine salita** è la distanza dal centro a cui il rilievo raggiunge il valore dei bordi. Con i valori predefiniti il rilievo passa da 24 a 200 m fra 145 e 300 m dal centro.

Quando trovi una combinazione che ti piace, premi **Salva questo terreno nella scena**. Unity usa i valori correnti del pannello e salva il terreno e i parametri in `SampleScene`, anche con l’anteprima chiusa. Acqua, materiali e percorsi degli animali vengono aggiornati. **Salva e avvia Play** esegue lo stesso salvataggio e avvia la partita dopo averlo completato. Il comando **Eco-Warden → Generate Forest Terrain** riusa gli ultimi parametri salvati. I valori riportati sotto sono quelli predefiniti.

## Generazione delle quote

La mappa da 768 × 768 m riprende il metodo descritto nella relazione dello Sprint 2. Il generatore ricava la forma dei rilievi dal rumore di Perlin a tre ottave e applica una curva per rimappare le quote. La prima ottava genera le forme più ampie, le altre aggiungono dettagli a frequenza doppia e peso pari a `0.28` volte quello dell’ottava precedente.

Dato un punto normalizzato $p=(u,v)$, $o$ indica l’offset ricavato dal seed `2026`. Il rumore normalizzato è la media pesata delle tre ottave, dove $P$ indica il campione di Perlin:

$$
n(p)=\frac{\sum_{i=0}^2 0.28^i P\left(o+5\cdot2^i p\right)}{1+0.28+0.28^2}
$$

La curva $C$ passa per $(0,0)$, $(0.45,0.28)$, $(0.70,0.74)$ e $(1,1)$. Questi punti sono tarati per la mappa di gioco. La distanza radiale $d=\sqrt{x^2+z^2}$ modula l’ampiezza del rilievo, che passa gradualmente da 24 m nel centro a 200 m verso il perimetro. La quota prima dello scavo dell’acqua è:

$$
h=9+\bigl(24+176\cdot\mathrm{smoothstep}(145,300,d)\bigr)C(n(p))
$$

Il lago è nella vallata, a `x = −73 m, z = −65 m`. Lo scavo del ruscello sfuma con $1-\mathrm{smoothstep}(25,38,h)$. [Generazione del rilievo](../Assets/Editor/ForestTerrainGenerator.cs) · [Lago e ruscello](../Assets/Editor/ForestTerrainGenerator.Water.cs)

## Coordinate e variazione

Per ogni punto della mappa dei materiali da 512 × 512 campioni, $p=(u,v)$ indica la posizione normalizzata nel terreno, $h$ la quota in metri nel mondo e $s$ la pendenza locale in gradi. La funzione logistica $\sigma(t)=1/(1+e^{-t})$ produce un peso continuo tra 0 e 1.

I tre campi $B$, $M$ e $F$ sono campioni di rumore frattale ricentrati nell'intervallo $[-1,1]$. Ogni campo usa tre ottave Perlin, con frequenza raddoppiata e peso moltiplicato per `0.28` a ogni ottava. Si indicano con $N(p,o,f)$ la media pesata delle tre ottave alla frequenza iniziale $f$ e con $o$ l'offset derivato dal seed `2026 XOR 0x51F15E`.

$$
\begin{aligned}
B &= 2N(p,o,6.5)-1 \\
M &= 2N(p,o+(24.1,13.8),17)-1 \\
F &= 2N(p,o+(6.3,51.7),41)-1 \\
h^* &= h+18B+7M \\
s^* &= s+10M+5F
\end{aligned}
$$

Il disturbo a grande scala sposta soprattutto la transizione in quota. Il rumore a scala intermedia e fine varia la pendenza effettiva e il margine sabbioso. Due punti con quota e pendenza molto simili possono quindi avere miscele diverse, mentre i pixel vicini tendono ad appartenere alla stessa chiazza.

## Formula dei pesi

$h_{min}$ è la quota minima del punto e dei quattro campioni a 5 m verso nord, sud, est e ovest. $L=8$ m è la quota dell'acqua. Il peso montano è $K=\mathrm{smoothstep}(130,315,d)$. Il peso del prato umido dipende dalla distanza euclidea $r$ dal centro del lago tramite $Q=1-\mathrm{smoothstep}(35,100,r)$.

$U$ è la quota relativa di erba d'altura, $R$ la propensione alla roccia e $A$ il peso della sabbia. $P$ favorisce la sabbia in prossimità dell'acqua. $W$ indica la frazione di erba umida fra gli strati erbosi.

$$
\begin{aligned}
U &= \sigma\left(\frac{h^*-27}{7}+0.36\frac{s^*-14}{10}+1.5K\right) \\
R &= 0.90\,\sigma\left(\frac{h^*-56}{10}+0.65K\right)\sigma\left(\frac{s^*-26}{6}+0.60K\right) \\
P &= \sigma\left(\frac{L-h_{min}}{0.55}\right) \\
D &= 2.45+1.65M+0.95F \\
A &= 0.93P\,\sigma\left(\frac{L+D-h}{0.8}\right) \\
G &= (1-A)(1-R) \\
W &= Q\,\mathrm{clamp}_{[0,1]}(0.74+0.14M)
\end{aligned}
$$

I cinque valori salvati nell'alphamap Unity sono $G(1-W)(1-U)$ per il prato, $G(1-W)U$ per l'erba d'altura, $(1-A)R$ per la roccia, $A$ per la sabbia e $GW$ per il prato umido. La somma è 1 prima della quantizzazione in Unity. I valori `27`, `56` e `26` sono i centri di base delle transizioni. La roccia affiora soprattutto sui versanti alti e ripidi. Il raccordo più ampio del peso montano lascia più spazio all'erba ai piedi delle montagne.

## Scelte per le texture

| Strato | Aspetto | Ripetizione sul terreno |
| --- | --- | --- |
| Prato | Verde più fresco con chiazze e grana | 10 m |
| Erba d'altura | Verde più secco, con tonalità paglia | 12 m |
| Roccia | Grigio caldo, fratture e rilievo più marcato | 16 m |
| Riva | Sabbia ocra a grana fine | 8 m |
| Prato umido | Verde più scuro e freddo | 9 m |

Ogni strato usa una mappa colore e una normal map da 256 × 256 pixel. Le immagini combinano tre scale di rumore periodico, con frequenze `4`, `15` e `61` per tassello. La mappa colore interpola fra due colori con pesi `0.48`, `0.34` e `0.18`. Il rilievo usa pesi `0.25`, `0.46` e `0.29`, poi si ottengono le normali dalle differenze fra pixel adiacenti. La roccia aggiunge una componente di frattura derivata dalla scala intermedia.

Il campionamento periodico fa coincidere i bordi dei tasselli. Mipmap e filtro trilineare attenuano la grana in lontananza. Le diverse dimensioni dei tasselli e la miscela fra materiali riducono la ripetizione visibile. Le normal map aggiungono dettaglio alla superficie illuminata. La heightmap del terreno definisce la geometria.

Il comando Unity **Eco-Warden → Generate Forest Terrain** rigenera strati, immagini e alphamap dallo stesso seed. Gli asset risultanti sono in [Assets/Scenes/SampleScene/Surface](../Assets/Scenes/SampleScene/Surface/).

## Verifica nella mappa

Nei punti di terra asciutta campionati ogni 10 m entro 60 m dal centro, la quota varia da 11,1 a 18,0 m. Il punto più alto campionato raggiunge 182,8 m. A 1,7 m sopra il centro della vallata, il profilo del terreno si alza di almeno 5,6° in tutte le direzioni campionate ogni grado. Il lago e il ruscello contengono acqua nei punti verificati. La NavMesh collega i 10 animali.
