# Bopl² — Direction artistique et sonore

Ce document fixe l'identité visuelle et sonore des cinq pouvoirs. Il sert de cahier des charges aux générateurs
d'assets (`tools/assetgen/icongen.py`, `tools/assetgen/sfxgen.py`) et aux *presenters* (VFX en jeu,
`src/Bopl2/Fx/Presenters/*.cs`). Tous les assets sont **générés par du code présent dans ce dépôt** (aucun fichier
tiers, aucune banque de sons, aucune police) : ils sont donc entièrement originaux et redistribuables sous la
licence du projet.

## 1. Principes communs

**Cohérence avec Bopl Battle.** Les icônes de Bopl sont des glyphes plats et ronds, avec un contour sombre épais,
deux ou trois aplats par couleur et un reflet net. Les effets en jeu sont lisibles avant d'être spectaculaires :
formes franches, peu de bruit et un mouvement qui raconte la règle.

**Une couleur par pouvoir**, choisie pour que les cinq restent distinctes l'une de l'autre et du décor (fond
bleu-gris, plateformes pierre et lilas, eau sombre) :

| Pouvoir   | Teinte | Clair     | Base      | Profond   | Accent             | Matière / métaphore         |
|-----------|--------|-----------|-----------|-----------|--------------------|-----------------------------|
| Contour   | vert   | `#b8f5cf` | `#3fcf86` | `#1b7a52` | écume `#f4fff8`    | onde élastique dans le sol  |
| Fatum     | violet | `#e4dcff` | `#9b82ff` | `#4b33b5` | bronze `#d9a441`   | fantôme, cloche, destin     |
| Soleil !  | or     | `#fff1c2` | `#ffc83d` | `#e07a1f` | iris : couleur du lanceur | œil, soleil, craie   |
| Carambole | ivoire / rouge | `#fffaf0` | `#efe6d2` | `#b9ab8c` | rouge `#e8434f`, craie `#4f9fe0` | bille de billard |
| Verre     | cyan   | `#e6fbff` | `#8fe3f5` | `#2f9fc2` | reflets `#ffffff`  | verre trempé, éclats        |

Encre de contour commune : `#1d1b2c`. Ombre portée : la même encre à 35 % d'opacité, décalée vers le bas.

**Règles de motion design** (pour tous les presenters) :
- *Anticipation* : chaque événement létal est annoncé par une forme qui se referme (anneau qui se contracte, œil
  qui s'ouvre, fissure qui court) au moins 0,3 s avant d'agir.
- *Accélération / décélération* : pas d'interpolation linéaire pour les apparitions ; on utilise `OutBack` pour
  ce qui jaillit, `OutCubic` pour ce qui se pose et `InCubic` pour ce qui disparaît.
- *Déformation* : les impacts écrasent (squash) puis rebondissent (stretch) ; les ondes s'étirent dans la direction
  de propagation.
- *Traînées dynamiques* : la longueur d'une traînée est proportionnelle à la vitesse réelle de la simulation, si
  bien qu'une traînée longue signifie toujours « rapide ».
- *Dissipation progressive* : rien ne disparaît d'un coup. L'alpha décroît selon une courbe, la taille continue
  de bouger et les particules ralentissent.
- *Superposition maîtrisée* : la couche « arrière » (derrière les slimes) porte les zones et les sols, la couche
  « avant » porte les impacts et les fantômes. Aucun flash plein écran.
- *Lisibilité d'abord* : l'option *EffectsIntensity* réduit le nombre de particules, jamais les indices de règle
  (anneaux, fantômes, cercles de craie, fissures). L'option *ReducedFlashes* plafonne les éclairs.

## 2. Fiches par pouvoir

### Contour — vert

- **Icône** : une dalle de pierre arrondie (gris-lilas, comme les plateformes) sur laquelle une grande vague verte
  déferle vers la droite. La vague naît du dessus de la dalle, sa crête d'écume s'enroule vers l'avant et son
  front retombe sur l'extrémité arrondie de la dalle. Deux traits de vitesse la suivent. Une seule vague suffit :
  à 64 px, deux fronts et un geyser se lisaient moins bien qu'une seule vague qui court.
- **Activation** : écrasement du lanceur vers sa surface (squash), puis un anneau d'impact aplati le long de la
  surface et de la poussière soulevée des deux côtés.
- **En cours** : deux fronts parcourent le contour de la plateforme. Chaque front est une bosse verte qui suit
  le contour, avec une crête claire et une traînée qui s'amenuise derrière lui. De petites gouttes d'écume en
  sont projetées.
- **Impact (projection)** : une étoile d'écume s'ouvre sous le slime projeté, avec une traînée verte dans la
  direction de la projection.
- **Crête** : une gerbe verticale (geyser) aux antipodes du point d'impact, qui retombe en gouttes.
- **Disparition** : les fronts s'éteignent en s'étalant.

### Fatum — violet

- **Icône** : un petit fantôme de slime en pointillés au bout d'une trajectoire en arc pointillé, sous une cloche
  de bronze.
- **Activation** : un gong. Une onde annulaire violette s'étend jusqu'au rayon exact de l'impulsion, puis se
  dissipe. Elle montre la portée réelle.
- **Marque** : pour chaque cible, un fantôme translucide apparaît (pop `OutBack`) au point du destin. Une ligne
  pointillée relie la cible à son fantôme, en suivant la trajectoire prédite. Autour du fantôme, un anneau-
  diaphragme se referme pendant 1,2 s : c'est le compte à rebours, qui se fige et vibre doucement pendant le
  regard de Soleil.
- **Glas** : l'anneau se referme complètement. Si la cible est sur son fantôme, le fantôme se colle au corps,
  avec un éclair violet et des éclats en croix (« clac » du destin). Si elle s'est échappée, le fantôme se
  disperse en fumée violette.

### Soleil ! — or

- **Icône** : un grand œil en amande ouvert, avec des rayons de soleil en guise de cils et une pupille sombre.
- **Décompte** : un œil fermé apparaît au-dessus de l'arène, en haut de l'écran. À chaque carillon (« un…
  deux… trois… »), il s'entrouvre un peu plus et un rayon s'ajoute.
- **Regard** : l'œil s'ouvre d'un coup (`OutBack`), avec l'iris dans la couleur du lanceur, et suit lentement
  les slimes. Un cercle de craie dorée se dessine (tracé animé) sous chaque slime : la zone de tolérance.
- **Pris** : un faisceau doré relie l'œil au slime pris, avec un déclic d'obturateur et un éclair blanc bref et
  local.
- **Fermeture** : la paupière tombe, les cercles de craie s'effacent en poussière.

### Carambole — ivoire et rouge

- **Icône** : une bille ivoire brillante cerclée d'une bande rouge, avec trois points rouges (les charges), des
  traits de vitesse et une petite étoile d'impact.
- **Activation** : un anneau ivoire se resserre sur le slime (craie), puis trois points rouges se mettent à
  orbiter autour de lui. Il y a un point par charge restante.
- **En cours** : un reflet ivoire vernis sur le slime et une traînée bleu craie dont la longueur suit la vitesse.
- **Choc** : l'étoile d'impact blanche s'écrase, de la poussière de craie bleue part et une flèche courte et
  nette indique la direction de sortie de la cible. Les autres effets se figent 3 images (hit-pause purement
  visuelle).
- **Fin** : les points restants tombent et s'éteignent.

### Verre — cyan

- **Icône** : une dalle de verre (rectangle arrondi horizontal, comme une plateforme) avec deux reflets
  diagonaux et une étoile de fissure d'où partent des éclats.
- **Vitrification** : un front de givre cristallin parcourt la plateforme depuis le point visé. Ensuite la
  plateforme garde un voile cyan translucide, des reflets diagonaux qui glissent lentement et un contour
  cristallin.
- **Avertissement** : un slime assez rapide pour se briser porte une traînée scintillante blanche et cyan.
- **Contact sans danger** : une petite onde « tink ».
- **Fissure** : une étoile de fissures dessinée au point de contact, qui reste jusqu'à la fin.
- **Bris** : le slime éclate en éclats triangulaires de sa couleur, avec des éclats de verre et un éclair cyan
  local.
- **Fin** : dans la dernière seconde, les reflets clignotent, puis le voile se retire du bord vers le centre.

## 3. Son

Format : WAV 16 bits mono 44,1 kHz, synthétisé par `tools/assetgen/sfxgen.py` (bibliothèque `dsp.py`), sans
aucun échantillon externe. Le mixage en jeu (polyphonie, intervalle minimum, *ducking*, panoramique selon la
position) est réglé dans `src/Bopl2/Audio/SoundTable.cs`.

Niveaux cibles (crête ≤ −1 dBFS, sans écrêtage) :
- **Signatures** d'activation : RMS ≈ −16 dBFS.
- **Impacts** : RMS ≈ −17 dBFS.
- **Retours légers** : RMS ≈ −24 dBFS.
- **Boucles** : RMS ≈ −29 dBFS, raccord sans clic.

Règles anti-fatigue : pas d'énergie soutenue au-dessus de 9 kHz (seuls des transitoires brefs y vont), pas de
grave soutenu sous 50 Hz, attaques douces (≥ 2 ms) sauf pour les clics voulus, queues courtes. Chaque pouvoir a
sa propre famille de timbres :
- **Contour** : membrane, sol et caoutchouc.
- **Fatum** : métal inharmonique, cloche et gong.
- **Soleil** : célesta, cordes douces et obturateur.
- **Carambole** : bois et ivoire.
- **Verre** : verre et cristal.

| id | rôle | durée | caractère |
|----|------|-------|-----------|
| `contour_slam` | activation | ~0,7 s | coup sourd dans le sol et wobble élastique descendant |
| `contour_ripple` | boucle | 1,0 s | grondement roulant léger, pulsé (raccord parfait) |
| `contour_fling` | projection | ~0,35 s | « plop » caoutchouteux montant |
| `contour_crest` | crête | ~0,8 s | geyser : souffle montant et éclaboussure |
| `contour_fizzle` | raté | ~0,3 s | petit « clonk » mat |
| `fatum_gong` | activation | ~1,4 s | gong grave inharmonique, attaque feutrée |
| `fatum_mark` | marque | ~0,5 s | scintillement vitreux discret |
| `fatum_pulse` | boucle | 0,6 s | battement de diaphragme régulier (tic sourd) |
| `fatum_toll` | glas | ~1,2 s | cloche claire inharmonique |
| `fatum_strike` | frappe | ~0,7 s | bloc métallique brutal sur un choral étouffé |
| `fatum_escape` | esquive | ~0,6 s | souffle aérien montant avec deux notes |
| `fatum_fizzle` | raté | ~0,4 s | gong étouffé, très court |
| `soleil_chime` | décompte | ~0,8 s | note de célesta (C5) ; *pitch* 1 / 1,26 / 1,5 pour do-mi-sol |
| `soleil_open` | ouverture | ~1,1 s | accord brillant en *swell* et souffle d'ouverture |
| `soleil_gaze` | boucle | 1,2 s | note tenue aiguë et douce (cordes et chœur) |
| `soleil_caught` | pris | ~0,45 s | déclic d'obturateur et zap bref |
| `soleil_close` | fermeture | ~0,6 s | battement de paupière : souffle descendant et tap grave |
| `soleil_fizzle` | raté | ~0,3 s | célesta assourdie |
| `carambole_on` | activation | ~0,5 s | crissement de craie bref et « tock » de bille |
| `carambole_clack` | choc | ~0,35 s | clac de billes ivoire sec et brillant (résonances ~2,5–4 kHz) |
| `carambole_off` | fin | ~0,4 s | bille qui roule et s'arrête (tic-tic-tic décroissant) |
| `verre_vitrify` | activation | ~0,9 s | cascade cristalline montante (givre) |
| `verre_touch` | contact | ~0,25 s | « tink » de verre léger |
| `verre_crack` | fissure | ~0,4 s | craquement sec et tintement |
| `verre_shatter` | bris | ~1,0 s | verre qui éclate : bruit filtré et nuée de partiels aigus qui décroissent |
| `verre_revert` | fin | ~0,6 s | glissando cristallin descendant vers un « tok » de pierre |
