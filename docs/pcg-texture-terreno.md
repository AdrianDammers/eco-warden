# Texture procedurali del terreno di Eco-Warden

Il generatore assegna a ogni punto sei pesi per prato, erba d'altura, roccia scura, riva sabbiosa, prato umido e roccia chiara. Quota, pendenza ed esposizione influenzano i pesi. Il rumore di Perlin rende irregolari le transizioni e crea chiazze coerenti fra punti vicini. Il seed `2026` permette di riprodurre la stessa distribuzione e le stesse texture. [Implementazione C#](../Assets/Editor/ForestTerrainGenerator.Materials.cs)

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

Il generatore scava tre laghi nella vallata. I centri in metri sono `(−73, −65)`, `(−145, 83)` e `(146, 19)` nelle coordinate `(x, z)`. La superficie del primo lago è a 8 m e quella degli altri due è a 10,5 m. Le sponde dei due nuovi laghi digradano verso l’acqua e hanno una fascia aperta dagli alberi. Per ogni lago, $d$ è la distanza ellittica calcolata dividendo lo scarto dal centro per i suoi raggi lungo X e Z. Il fondo, rispettivamente a 2,5 m, 3,3 m e 3,9 m, sfuma nel terreno tramite $\mathrm{smoothstep}(0.54,1.38,d+0.14(P-0.5))$. I livelli alimentano anche i materiali di riva, i limiti di guado e le esclusioni della NavMesh in acqua profonda. [Generazione del rilievo](../Assets/Editor/ForestTerrainGenerator.cs) · [Generazione dei laghi](../Assets/Editor/ForestTerrainGenerator.Water.cs)

## Coordinate e variazione

Per ogni punto della mappa dei materiali da 512 × 512 campioni, $p=(u,v)$ indica la posizione normalizzata nel terreno, $h$ la quota in metri nel mondo e $s$ la pendenza locale in gradi. La funzione logistica $\sigma(t)=1/(1+e^{-t})$ produce un peso continuo tra 0 e 1.

I tre campi $B$, $M$ e $F$ sono campioni di rumore frattale ricentrati nell'intervallo $[-1,1]$. Ogni campo usa tre ottave Perlin, con frequenza raddoppiata e peso moltiplicato per `0.28` a ogni ottava. Si indicano con $N(p,o,f)$ la media pesata delle tre ottave alla frequenza iniziale $f$ e con $o$ l'offset derivato dal seed `2026 XOR 0x51F15E`.

$$
\begin{aligned}
B &= 2N(p,o,6.5)-1 \\
M &= 2N(p,o+(24.1,13.8),17)-1 \\
F &= 2N(p,o+(6.3,51.7),41)-1 \\
h^* &= h+18B+7M \\
s^* &= s+7M+4F
\end{aligned}
$$

Il disturbo a grande scala sposta soprattutto la transizione in quota. Il rumore a scala intermedia e fine varia la pendenza effettiva e il margine sabbioso. Due punti con quota e pendenza molto simili possono quindi avere miscele diverse, mentre i pixel vicini tendono ad appartenere alla stessa chiazza.

## Formula dei pesi

$h_{min}$ è la quota minima del punto e dei quattro campioni a 5 m verso nord, sud, est e ovest. $L$ è la quota dell'acqua del bacino locale. Il peso montano è $K=\mathrm{smoothstep}(130,315,d)$. Il peso del prato umido usa la distanza stimata $s$ dalla riva più vicina tramite $Q=1-\mathrm{smoothstep}(0,58,s)$.

$U$ è la frazione di erba più secca, $R$ la propensione alla roccia e $A$ il peso della sabbia. $P$ favorisce la sabbia in prossimità dell'acqua. $W$ indica la frazione di erba umida fra gli strati erbosi. L'esposizione $E=0.5n_x-0.8660254n_z$ è il prodotto scalare tra la componente orizzontale della normale al terreno e la direzione verso la luce della scena. Il contributo è quasi nullo sul piano e cresce sui versanti orientati verso la luce.

$$
\begin{aligned}
U &= \sigma\left(\frac{h^*-34}{17}+0.65\frac{s^*-14}{12}+0.8K+5.5E\right) \\
R &= \left(0.34+0.63\,\sigma\left(\frac{h^*-54}{15}+0.45K\right)\right)\sigma\left(\frac{s^*-35}{4.5}+0.35K+0.88E\right) \\
P &= \sigma\left(\frac{L-h_{min}}{0.55}\right) \\
D &= 2.45+1.65M+0.95F \\
A &= 0.93P\,\sigma\left(\frac{L+D-h}{0.8}\right) \\
G &= (1-A)(1-R) \\
W &= Q\,\mathrm{clamp}_{[0,1]}(0.74+0.14M)
\end{aligned}
$$

La frazione di roccia chiara è $C_r=\sigma(8J+1.3M+0.9E)$, dove $J=2N(p,o+(42.8,67.4),3.3)-1$. La frequenza bassa di $J$ fa variare il tipo di roccia su interi gruppi di versanti. Il rumore intermedio e l'esposizione modulano i bordi delle zone.

I sei valori salvati nell'alphamap Unity sono $G(1-W)(1-U)$ per il prato, $G(1-W)U$ per l'erba d'altura, $(1-A)R(1-C_r)$ per la roccia scura, $A$ per la sabbia, $GW$ per il prato umido e $(1-A)RC_r$ per la roccia chiara. La somma è 1 prima della quantizzazione in Unity. La pendenza fa affiorare la roccia anche sulle scarpate basse. L'altitudine aumenta la quantità di roccia disponibile e i pendii più dolci lasciano spazio all'erba. L'esposizione favorisce il tono secco sui versanti al sole.

## Scelte per le texture

| Strato | Aspetto | Ripetizione sul terreno |
| --- | --- | --- |
| Prato | Verde più fresco con chiazze e grana | 10 m |
| Erba d'altura | Verde oliva più chiaro del prato | 12 m |
| Roccia scura | Grigio ardesia, fratture e rilievo più marcato | 16 m |
| Riva | Sabbia ocra a grana fine | 8 m |
| Prato umido | Verde più scuro e freddo | 9 m |
| Roccia chiara | Grigio chiaro con trama più fine | 22 m |

Ogni strato usa una mappa colore e una normal map da 256 × 256 pixel. Le immagini combinano tre scale di rumore periodico, con frequenze `4`, `15` e `61` per tassello. La mappa colore interpola fra due colori con pesi `0.48`, `0.34` e `0.18`. Il rilievo usa pesi `0.25`, `0.46` e `0.29`, poi si ottengono le normali dalle differenze fra pixel adiacenti. La roccia scura aggiunge una componente di frattura derivata dalla scala intermedia.

Il campionamento periodico fa coincidere i bordi dei tasselli. Mipmap e filtro trilineare attenuano la grana in lontananza. Le diverse dimensioni dei tasselli e la miscela fra materiali riducono la ripetizione visibile. Le normal map aggiungono dettaglio alla superficie illuminata. La heightmap del terreno definisce la geometria.

Il comando Unity **Eco-Warden → Aggiorna materiali del terreno** rigenera gli strati e ricalcola i pesi dei materiali sulla mappa già salvata. **Generate Forest Terrain** rigenera anche il rilievo. Gli asset risultanti sono in [Assets/Scenes/SampleScene/Surface](../Assets/Scenes/SampleScene/Surface/).

## Vegetazione procedurale

**Eco-Warden → Rigenera vegetazione** ripopola la scena salvata e aggiorna i percorsi degli animali. Il generatore usa lo stesso seed del terreno. Cerca fino a 12 centri per i boschi su terreno erboso, asciutto e in lieve pendenza. I raggi variano fra 83 e 112 m. I centri sono separati dalla somma dei raggi più altri 14 m, così rimangono zone aperte tra i boschi. La ricerca parte vicino alla radura iniziale e poi si estende al resto della mappa.

Per ogni punto, `d` è la minima distanza da un centro divisa per il raggio del relativo bosco. La copertura è `C = 1 - smoothstep(0,66; 1; d + 0,30 × (PerlinFBM - 0,5))`, con `smoothstep` da 0 a 1 tra i due estremi. Il rumore rende irregolare il perimetro. La formula `4 × C × (1 - C)` dà più peso alla fascia di transizione.

- **Alberi.** La probabilità è proporzionale a `C` e al peso dei materiali erbosi. Crescono su pendii fino a 27°, sotto gli 83 m e ad almeno 5 m l'uno dall'altro. La radura iniziale ha un raggio minimo di 55 m senza alberi. I tronchi hanno collisioni e la NavMesh li include nel calcolo dei percorsi.
- **Cespugli.** Si raggruppano nella fascia di transizione dei boschi e in chiazze lungo i laghi. Alcuni crescono anche nel sottobosco. La variante fiorita compare in una parte delle posizioni.
- **Erba, fiori, funghi e felci.** Unity li disegna come dettagli del terreno. L'erba forma chiazze larghe, più fitte vicino ai margini dei boschi. I fiori crescono soprattutto nelle parti aperte. Le felci e le due varianti di funghi si concentrano nel sottobosco o vicino all'acqua.
- **Rocce, tronchi e ceppi.** Le rocce muschiose si trovano nel bosco e lungo le rive. I tronchi e i ceppi compaiono sulle superfici meno inclinate dei boschi. Gli elementi seguono l'inclinazione del terreno e mantengono spazio intorno ai tronchi degli alberi.

Alberi, erba, fiori, funghi e rocce riusano i modelli Pure Poly già nel progetto. Cespugli, tronchi e ceppi vengono dal [Low-poly Forest Kit di Toolbench](https://toolbenchdev.com/gamedev/cc0-game-assets/low-poly-forest-kit/). La [felce di Quaternius](https://poly.pizza/m/jqcanvH7D6) è stata convertita in FBX e ridimensionata. Entrambe le fonti distribuiscono questi modelli con licenza CC0.

## Verifica nella mappa

I tre laghi hanno superfici separate e il terreno resta asciutto lungo il tracciato del vecchio torrente, fuori dal lago originale. La NavMesh collega i 10 animali.
