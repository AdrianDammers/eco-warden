# Animali che compaiono in base all'habitat

Questo documento spiega come Eco-Warden decide dove compaiono gli animali a inizio partita. Prima ogni animale compariva in un punto casuale. Ora lo spawner legge il paesaggio generato e mette ogni specie nella zona che preferisce, a gruppi per le specie che vivono in branco. Come per i laghi, il testo è pensato come base per la relazione. [Spawner](../Assets/Scripts/AnimalSpawner.cs) · [Misure di habitat](../Assets/Scripts/HabitatMap.cs)

## 1. Il problema di partenza

Lo spawner di Theo metteva ogni animale in un punto casuale con queste regole:
- direzione casuale attorno al campo;
- distanza dal campo tra 40 e 120 m;
- punto camminabile sul NavMesh;
- almeno 30 m da ogni altro animale.

Due conseguenze:
- **L'ambiente non contava.** Bosco, prato e laghi creati dal generatore non avevano effetto, e il campo `habitat` delle schede della guida era solo testo.
- **Niente branchi.** I 30 m minimi separavano anche gli animali della stessa specie.

Durante il colloquio la prof ha chiesto di integrare il lavoro sull'ambiente con quello sugli animali, per esempio facendo comparire certe specie solo in certe zone.

## 2. Obiettivo

- Ogni specie compare **nella zona adatta**, coerente con la sua scheda nella guida.
- Le specie che vivono in gruppo compaiono **a branchi**, quelle solitarie da sole.
- **Ogni partita è un po' diversa**: non sempre lo stesso punto.
- **Nessuna modifica** alla macchina a stati di Theo né ai prefab degli animali.
- **Compatibilità:** una specie senza preferenze si comporta come prima.

## 3. Le misure di habitat

`HabitatMap` legge il paesaggio mentre il gioco gira. Per qualsiasi punto calcola sei misure tra 0 e 1, più la pendenza:

| Misura | Come si calcola | 1 vuol dire |
|---|---|---|
| `water` | distanza dalla riva del lago più vicino, che perde effetto in 40 m | sulla riva |
| `forest` | alberi entro 15 m dal punto, con 12 alberi che valgono 1 | bosco fitto |
| `forestEdge` | $4\,f(1-f)$, dove $f$ è il bosco | metà bosco e metà aperto, cioè il margine |
| `open` | $(1-f)\cdot$ pianura, dove la pianura scende da 1 a 0 tra 8° e 20° di pendenza | prato aperto |
| `nearCamp` | distanza dal campo, da 1 al limite interno dello spawn fino a 0 al limite esterno | vicino al campo |
| `altitude` | quota sopra il fondovalle, che arriva a 1 a 40 m più in alto | in quota |

Le misure vengono direttamente da quello che ha creato il generatore:
- i laghi da `InlandWater.basins`;
- gli alberi dagli oggetti sotto `Generated Vegetation/Trees`;
- quota e pendenza dal terreno.

Gli alberi vengono contati una volta sola all'avvio in una griglia di celle da 4 m, così ogni lettura è veloce.

## 4. Le preferenze delle specie

Ogni specie ha un peso da −1 a 1 per ogni misura: −1 vuol dire che evita quella zona, 1 che la cerca. Ha anche una dimensione minima e massima del gruppo. Il punteggio di un punto è la somma pesata:

$$
\text{punteggio}=\sum_i w_i\,m_i
$$

| Specie | Pesi | Gruppo | Motivo |
|---|---|---|---|
| Alce | acqua 1, margine 0,5, campo −0,3 | 1 | vive vicino a zone umide e laghi, solitario |
| Cervo | margine 1, prato 0,3, acqua 0,2, campo −0,2 | 2–4 | pascola tra bosco e radura |
| Tigre | bosco 1, prato −0,5, campo −0,8 | 1 | invasiva e nascosta: bosco fitto, lontano dal campo |
| Cavallo | prato 1, campo 0,6, bosco −0,5 | 3–4 | domestico: pascolo aperto vicino al campo |
| Pollo | campo 1, prato 0,6, bosco −0,5 | 3–4 | domestico: resta vicino al campo |

Le preferenze sono nella sezione **Habitats and herds** dello spawner nella scena. Si cambiano dall'Inspector senza toccare il codice. La capra, se un giorno ci sarà, avrebbe solo bisogno di peso alto su quota e di una dimensione del gruppo.

## 5. L'algoritmo

1. **Copie:** si creano le copie degli animali, come prima.
2. **Specie:** si raggruppano gli animali per specie.
3. **Gruppi:** il numero di animali di una specie viene diviso in gruppi di grandezza casuale tra il minimo e il massimo. Se l'ultimo gruppo verrebbe più piccolo del minimo, si unisce al precedente, così non restano animali isolati per caso.
4. **Posto del gruppo.** Si provano 150 punti a caso nell'anello dello spawn. Un punto si scarta se:
   - non è camminabile;
   - è a meno di 30 m da un altro gruppo;
   - è a meno di 70 m da un altro gruppo della stessa specie;
   - la pendenza supera i 25°.

   Ogni punto rimasto riceve il punteggio dell'habitat, e il gruppo va in uno dei **5 migliori**, scelto a caso. Così il posto è sempre adatto, ma non è sempre lo stesso.
5. **Membri:** il primo animale sta nel punto scelto, gli altri attorno entro 12 m e ad almeno 3 m l'uno dall'altro.
6. **Specie senza preferenze:** i loro animali vengono messi uno a uno a caso, come prima.

Per ogni gruppo lo spawner scrive nella console la specie, la grandezza, il punteggio e le misure del posto scelto, così si può controllare.

**Perché più branchi per specie e non uno solo:**
- la mappa resta da esplorare;
- la quota di caccia del cervo, che è 2, resta una scelta e non "li trovi tutti insieme";
- uno sparo, che allarma gli animali entro 25 m, non fa scappare l'intera specie;
- di solito ci sono più zone adatte a ogni specie.

## 6. Modifiche alla scena

- **Zona di spawn più larga, da 120 a 160 m dal campo.** I laghi generati hanno le rive a circa 100–135 m dal campo: con 120 m gli alci arrivavano appena al bordo della zona d'acqua. **Questo valore l'aveva scelto Theo**, quindi va concordato con lui.
- **Punti provati per gruppo: 150.** Con 80, l'ultima delle 5 tigri solitarie trovava solo posti poco adatti.

## 7. Risultati

Misure medie degli animali nel posto dove compaiono, confrontate con 400 punti camminabili presi a caso nella stessa zona. I dati sono di due partite di prova del 9 dicembre 2026, e i file completi sono in `Art/PCG/spawn_habitats_run*.txt`.

| | acqua | bosco | margine | prato | campo |
|---|---|---|---|---|---|
| **Punti a caso** | 0,15 | 0,30 | 0,17 | 0,46 | 0,53 |
| Alce (3) | **0,96 / 0,97** | 0,19 / 0,08 | 0,55 / 0,25 | 0,00 / 0,00 | 0,26 / 0,28 |
| Cervo (8) | 0,12 / 0,01 | 0,71 / 0,44 | **0,71 / 0,92** | 0,23 / 0,43 | 0,55 / 0,32 |
| Tigre (5) | 0,00 / 0,17 | **0,95 / 0,85** | 0,17 / 0,15 | 0,05 / 0,01 | 0,31 / 0,08 |
| Cavallo (7) | 0,05 / 0,00 | 0,00 / 0,02 | 0,00 / 0,09 | **0,99 / 0,97** | 0,85 / 0,91 |
| Pollo (7) | 0,00 / 0,00 | 0,00 / 0,00 | 0,00 / 0,00 | 0,83 / 0,80 | **0,95 / 0,98** |

Distanza media dal compagno più vicino della stessa specie:
- **branchi:** 6–17 m per polli, cavalli e cervi;
- **solitari:** 93–135 m per gli alci e 95–128 m per le tigri.

Immagini dall'alto della prima e della seconda partita: `Art/PCG/spawn_habitats_top_run1.png` e `..._run2.png`. Colori: viola alce, rosso tigre, arancione cervo, blu cavallo, bianco pollo.

## 8. Verifiche

- **Build di sviluppo** con uno script di test temporaneo, poi tolto. Lo script ha misurato le posizioni dopo lo spawn e ha fatto la foto dall'alto. Fatte 3 partite, il 9 dicembre 2026.
- **Gruppi:** dopo la correzione dei gruppi troppo piccoli i polli sono 4+3, i cavalli 3+4 e i cervi 4+2+2.
- **Non verificato:** come si comportano i branchi durante la partita. Il movimento è quello di Theo, quindi ogni animale vaga per conto suo e il gruppo piano piano si allarga. Come restano nelle zone durante la partita è nel capitolo 10.

## 9. Un problema incontrato: iCloud e la cache di Unity

Le prime build avevano la scena danneggiata: il gioco non partiva e diceva che `level0` era corrotto.

**Come l'ho trovato.** Una build con le preferenze vuote era ancora danneggiata, mentre una build con lo spawner vecchio funzionava. Quindi il problema era nella struttura dello spawner, non nei dati.

**La causa.** Il progetto sta in iCloud Drive, che crea copie dei file con nomi come `TypeDb-All 2.json` quando li trova in conflitto. Unity leggeva anche queste copie, che descrivevano lo spawner vecchio con 5 campi, e scriveva la scena con quella struttura. Il gioco invece si aspettava quella nuova.

**La soluzione.** Ho cancellato le copie in `Library/BuildPlayerData`. Sono file di cache che Unity rigenera.

**Il rischio resta** finché il progetto sta in iCloud. Conviene spostarlo fuori da iCloud, o almeno escludere `Library` dalla sincronizzazione.

## 10. Durante la partita: gli animali tornano verso le loro zone

Questo è il punto 3 delle richieste della prof. Prima l'habitat contava solo allo spawn: vagando a caso, piano piano ogni animale usciva dalla sua zona.

**Come funziona.** Le misure e le preferenze sono le stesse dello spawn.
- **Quando vaga**, nello stato Wander di Theo, ogni volta che sceglie una nuova meta l'animale prova 6 punti a caso entro 10 m. Scarta quelli troppo ripidi e va verso quello che si adatta meglio alla sua specie.
- **Una volta su cinque** prende invece un punto del tutto a caso, così gli animali continuano a esplorare e non si fermano sul punto migliore. La proporzione è il campo *Habitat Pull* dello spawner (0,8). Con 0 l'attrazione è spenta del tutto.
- **Quando ha fame**, tra le macchie d'erba abbastanza fitte sceglie quella più adatta alla sua specie, invece di quella con più erba. Senza questo il pascolo trascinava gli animali fuori zona: per esempio un cervo lasciava il margine del bosco per l'erba fitta del prato.

**Dove sta il codice.**
- `AnimalSpawner.PickWanderTarget` e `AnimalSpawner.HabitatRating`;
- in `AnimalFSM.cs` cambia una sola riga di Wander;
- in `GrassField.FindGrass` c'è una preferenza opzionale, che `AnimalNeeds` usa.

**La prova.** Il 10 dicembre 2026 ho fatto 3 partite in build, con uno script di test poi tolto. In ogni partita il gioco gira 10 minuti a velocità 4× e il giocatore resta fermo al campo. Il test confronta quanto il posto di ogni animale sano è adatto alla sua specie in due momenti, allo spawn e in media nei minuti 5–10. Il valore è la somma pesata del capitolo 4.

| | Allo spawn | Minuti 5–10 | Quanto resta |
|---|---|---|---|
| Con attrazione, partita 1 | 1,16 | 1,03 | 89% |
| Con attrazione, partita 2 | 1,08 | 0,94 | 87% |
| Senza attrazione | 1,08 | 0,49 | 45% |

Senza attrazione gli animali perdono più di metà dell'adattamento al loro posto, con l'attrazione quasi niente. Per specie, nelle due partite con l'attrazione:
- **cervi:** il margine del bosco sale da 0,56–0,61 a 0,88–0,91, perché si spostano verso posti migliori di quelli dello spawn;
- **alci:** restano sulle rive, con acqua 0,93–0,94;
- **tigri:** il bosco va da 0,71 a 1,00 in una partita e da 0,71 a 0,56 nell'altra, contro 0,31 senza attrazione;
- **polli e cavalli:** si allontanano un po' dal campo, con il prato del cavallo che scende da 0,95 a 0,47–0,56, ma meno che senza attrazione. Il motivo è che la vicinanza al campo cambia piano: tra 40 e 160 m scende in modo uniforme, quindi in un passo di 10 m la differenza è piccola.

**Nessuna eccezione nel log** in nessuna partita.

## 11. Limiti e sviluppi

- **I branchi si allargano col tempo**, perché il movimento non tiene insieme il gruppo. Servirebbe il flocking.
- **Cavalli e polli si allontanano un po' dal campo** anche con l'attrazione, per il motivo spiegato nel capitolo 10. Si potrebbe dare più peso alla vicinanza al campo, o farla scendere più in fretta.
- **Il bosco è misurato contando alberi entro 15 m.** I cespugli e la densità dell'erba non contano.

## 12. Testo breve per la relazione (in inglese)

> To connect the generated environment with the animal agents, the spawner now places each species according to its habitat. At start-up, a HabitatMap reads the landscape produced by the PCG generator and rates any point with six features in [0, 1]: distance to the nearest lake shore, forest density (trees counted within 15 m), forest edge (4f(1−f)), open meadow (few trees on flat ground), closeness to the camp and altitude. Each species has a weight in [−1, 1] for every feature and a herd size range: moose look for lake shores, deer for forest edges, the invasive tiger for dense forest far from the camp, and the domestic horses and chickens for open meadows near the camp. Each species is split into herds; for each herd the spawner samples 150 walkable points, discards steep ones and those too close to other herds, scores the rest with the weighted sum of features and picks one of the five best at random, so that placements are habitat-consistent but vary between games. Herd members are placed within 12 m of the chosen point. Compared with random walkable points (water 0.15, forest 0.30, forest edge 0.17, meadow 0.46), moose spawned at water 0.96, tigers at forest 0.90, deer at forest edge 0.82 and horses in meadows at 0.98 on average over two test runs.

> The same habitat ratings keep the animals in their zones during the game. When an animal in the Wander state picks its next destination, it samples six points within 10 m and walks to the one that suits its species best; one time in five it takes a random point instead, so that animals still roam. Hungry animals likewise prefer grass patches in their own habitat. In three 10-minute test runs at 4× speed, the animals kept 87–89% of their spawn habitat rating with this attraction, against 45% with purely random wandering.
