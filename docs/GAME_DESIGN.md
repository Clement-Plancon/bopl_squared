# Bopl² — Document de game design

> **Version 1.0.2.** Ce document décrit les cinq pouvoirs **tels qu'ils sont implémentés**. Les sources de vérité sont
> `src/Bopl2.Simulation/Core/Tuning.cs` (toutes les constantes de gameplay) et `src/Bopl2.Simulation/Powers/*.cs`
> (toutes les règles). Si ce document et le code divergent, le code fait foi.
>
> **Aucun de ces comportements n'a encore été observé dans le jeu.** La simulation est couverte par des tests
> unitaires contre un faux jeu, mais rien n'a été lancé dans Bopl Battle (voir la [section 6](#6-limites-connues)).

**Conventions**

- **Unités** : les unités du monde du jeu (u) et les secondes (s). Un slime mesure environ 1,5 u de large (rayon
  ≈ 0,76 u). « Une largeur de slime » vaut donc ≈ 1,5 u.
- **Références natives** (commentaire de `Tuning.cs`, mesurées sur les valeurs par défaut du jeu) : marche 19 u/s,
  saut 30 u/s, paramètre de chute maximale 27 u/s.
- **Gravité native**, telle que le pont la lit (`GameBridge.ReadGravity`, formule de `PlayerPhysics.AddGravityFactor`
  reproduite par des mods publiés) : à chaque tick en l'air, le jeu retire `a` à la vitesse verticale
  (`a = gravity_accel × gravity_modifier`, divisé par deux sur les niveaux spatiaux), puis applique une traînée
  verticale de `a / maxFall`. La vraie vitesse terminale de chute est donc `maxFall − a`.
- **Estimations.** Les valeurs notées « (estimation) » supposent les valeurs de repli du pont (a = 1,6 u/s par tick,
  maxFall = 27 u/s, d'où une vitesse terminale ≈ 25,4 u/s ; course 19 u/s ; saut 30 u/s) et un tick de 1/50 s, la
  valeur de repli de `PowerWorld.TickDt`. En jeu, la simulation lit la gravité, la vitesse de course et la vitesse
  de saut de chaque slime (`PlayerPhysics`), et relit à chaque tick le pas que le jeu passe à sa simulation.

## Sommaire

1. [Vision et piliers](#1-vision-et-piliers)
2. [Les pouvoirs natifs et l'espace de design libre](#2-les-pouvoirs-natifs-et-lespace-de-design-libre)
3. [La phase de concepts](#3-la-phase-de-concepts)
4. [Fiches des cinq pouvoirs](#4-fiches-des-cinq-pouvoirs) :
   [règles communes](#40-règles-communes-aux-cinq-pouvoirs) · [Contour](#41-contour) · [Fatum](#42-fatum) ·
   [Soleil !](#43-soleil-) · [Carambole](#44-carambole) · [Verre](#45-verre)
5. [Équilibrage](#5-équilibrage)
6. [Limites connues](#6-limites-connues)

Documents liés : [analyse des pouvoirs natifs](design/01_native_analysis.md) ·
[direction artistique et sonore](design/02_art_and_audio.md) · [matrice de synergies](SYNERGY_MATRIX.md) ·
[documentation technique](TECHNICAL.md).

---

## 1. Vision et piliers

### 1.1 Vision

Bopl² ajoute à Bopl Battle cinq pouvoirs qui pourraient être natifs. Chacun tient en une phrase et se reconnaît à
une couleur, une forme et un son. Chacun agit **uniquement à travers la physique du jeu** (il écrit des vitesses et
tue par le chemin de mort natif), si bien que tout ce qui existe déjà dans l'arène interagit avec lui.

L'objectif est d'avoir cinq pouvoirs exceptionnels plutôt que cinquante pouvoirs moyens. Ce ne sont pas cinq
variantes de projectile ou d'explosion, mais cinq **verbes nouveaux**, pris chacun dans un espace que ni le jeu ni
les mods existants n'occupent.

| Pouvoir | La règle en une phrase | Verbe |
|---|---|---|
| **Contour** | Frappez une plateforme : deux ondes en font le tour, projettent ceux qui s'y tiennent, puis jaillissent en crête de l'autre côté. | propager |
| **Fatum** | Chaque ennemi proche voit où son élan le portera dans 1,2 s. Au glas, celui qui y est encore est frappé. | prédire |
| **Soleil !** | « Un, deux, trois… soleil ! » : pendant 1,2 s, quiconque bouge est pris, le lanceur compris. | figer |
| **Carambole** | Pendant 4 s, vous êtes une bille de billard : ce que vous percutez emporte votre élan. | transmettre |
| **Verre** | Une plateforme devient du verre : on peut y tomber sans risque, mais y être projeté tue. | piéger |

### 1.2 Piliers

| # | Pilier | Exigence | Comment Bopl² la tient |
|---|---|---|---|
| 1 | **Facile à apprendre, difficile à maîtriser** | Une règle par pouvoir, énonçable en une phrase et visible à l'écran. | La maîtrise vient de la géométrie et du timing, pas de règles cachées : le point d'impact et les antipodes de Contour, le choix du moment de Fatum (une cible balistique ne peut presque plus changer sa trajectoire), le placement du décompte de 1,5 s de Soleil, les angles de coupe et les masses de Carambole, le choix de la plateforme à vitrifier pour Verre. |
| 2 | **Rôles offensifs, défensifs et stratégiques** | Chaque pouvoir a plusieurs usages. | Carambole sert de frein d'urgence et d'éjection. Soleil est une arme et une remise à zéro d'une poursuite perdue. Contour déplace l'adversaire et sert de tremplin. Fatum est un finisseur et un outil de contrôle (il force un changement de trajectoire). Verre est un piège et une zone interdite aux corps rapides. |
| 3 | **Émergence** | Les situations naissent des interactions, pas d'un script. | Les pouvoirs n'ajoutent aucun objet au jeu : ils écrivent des vitesses et tuent par le chemin natif. Un slime projeté par Contour ou Carambole reste un corps natif ordinaire, qui rencontre l'eau, les zones mortelles, les Tesla et les trous noirs. Les cinq pouvoirs se lisent aussi entre eux : le regard de Soleil suspend Fatum, une projection devient une mort sous le regard, un choc de Carambole contre du Verre fait éclater la cible. |
| 4 | **Bons seuls, meilleurs combinés** | Aucun pouvoir n'est un simple accessoire, aucun ne suffit à tout. | Deux pouvoirs ne tuent jamais seuls (Contour, Carambole). Les trois pouvoirs létaux demandent trois réponses opposées : Fatum dit « change ce que tu fais », Soleil « ne change rien », Verre « arrive lentement ». Chaque pouvoir crée donc exactement la situation qu'un autre punit. |
| 5 | **Cohérence avec la physique et le rythme de Bopl** | Des nombres à l'échelle du jeu, des effets courts. | Les vitesses sont calibrées sur les références natives : la projection de Contour (24 u/s selon la normale) vaut ≈ 80 % d'un saut, sa crête (38 u/s) ≈ 1,3 saut. Le seuil de Verre est un multiple de l'impact le plus rapide que les mouvements propres de chaque slime (chute, course, saut) peuvent produire contre la face touchée, et Fatum prédit avec la formule de gravité du jeu. Les cooldowns vont de 7 à 15 s et les effets durent au plus 6 s, comme les natifs (recharges de 2 à 12 s, effets ≤ 6 s). Seul Soleil ! dépasse cette plage (15 s). Tout effet se termine : rien ne s'installe. |
| 6 | **Équilibre par contraintes, risque et contre-jeu** | Chaque menace a une réponse, chaque lanceur prend un risque. | Le lanceur n'est jamais complètement à l'abri : le regard de Soleil le juge aussi, son propre Verre peut le tuer, la crête de Contour le projette, une Carambole percutée part à la place de l'autre. Chaque menace létale est annoncée : 1,2 s de compte à rebours visible (Fatum), 1,5 s de décompte puis des cercles exacts (Soleil), des fissures et une traînée d'alerte (Verre). Un raté est remboursé (recharge de 1 à 1,5 s au lieu du cooldown complet), mais il ne produit aucun effet. |
| 7 | **Lisibilité instantanée** | On comprend ce qui se passe en une fraction de seconde. | Chaque pouvoir a sa couleur. Une forme se referme avant ce qui tue : l'anneau-diaphragme de Fatum, l'œil de Soleil, les fissures de Verre. Les zones dessinées sont les zones exactes de la règle : rayon de l'impulsion de Fatum, cercle de frappe, cercle de craie (rayon du slime + 0,75 u). L'option *EffectsIntensity* réduit les particules, jamais les indices de règle. |

### 1.3 Contraintes non négociables

- **Déterminisme lockstep.** Toutes les décisions sont prises en virgule fixe, à partir de l'état déjà synchronisé
  entre les pairs. Aucune valeur de gameplay n'est configurable : deux joueurs aux réglages différents restent
  synchronisés, et personne ne peut changer les règles pour soi.
- **Les morts passent par le chemin natif.** Tous les pouvoirs tuent avec `PlayerCollision.killPlayer`. La mort est
  créditée au lanceur, et un même corps n'est tué qu'une fois par tick. Aucun pouvoir n'annule, ne retarde ni ne
  redirige une mort native : c'est la raison du rejet de Sursis (§ 3.4).
- **Nettoyage.** Tout effet se termine, ou est réinitialisé à chaque changement de manche, chargement de niveau ou
  redémarrage. Aucun objet ne reste derrière.
- **Hooks éprouvés.** Bopl² n'utilise que des lectures et écritures déjà employées par des mods publiés : positions,
  vitesses, rayons, contours des plateformes, mort native (voir [TECHNICAL.md](TECHNICAL.md), § 4).

---

## 2. Les pouvoirs natifs et l'espace de design libre

### 2.1 Résumé de l'analyse

L'analyse complète est dans [`docs/design/01_native_analysis.md`](design/01_native_analysis.md). Les natifs se
rangent en sept familles de verbes :

| Famille | Pouvoirs natifs | Verbe |
|---|---|---|
| Mobilité | Dash, Engine, Roll, Grappling hook, Blink-teleport, Teleport | se déplacer |
| Projectiles | Bow, Grenade, Missile, Mine, Smoke, Meteor | toucher à distance |
| Contrôle de zone | Spike, Tesla coil, Black hole, Platform, Smoke | interdire ou créer du terrain |
| Transformations | Rock, Roll, Drill, Invisibility, Growth / Shrink ray, Duplicator | changer de corps |
| Physique pure | Gust, Push, Macho throw, Magnet gun | pousser, saisir, lancer |
| Temps | Time stop | geler le monde |
| Méta | Revive, Random | seconde vie, hasard |

Ce qui fait la qualité d'un pouvoir natif, et que Bopl² doit égaler :

1. **Un verbe, une silhouette, un son**, reconnaissables au milieu d'un chaos à quatre joueurs.
2. **Tout est un objet physique qui interagit avec tout** : les flèches poussent les plateformes, le trou noir avale
   les grenades, Gust repousse la fumée, Time stop gèle tout. C'est la source principale de l'émergence.
3. **Un coup suffit à tuer** : la lisibilité et les fenêtres de réaction comptent plus que les dégâts, et chaque
   pouvoir dangereux a son télégraphe.
4. **La profondeur vient des combinaisons** entre deux ou trois emplacements de capacité.
5. **Le rythme** : des recharges de 2 à 12 s et des effets courts (≤ 6 s), si bien que la carte se réinitialise sans
   cesse.

### 2.2 Les mécanismes natifs sur lesquels reposent les pouvoirs

| Mécanisme natif | Ce que Bopl² en fait | Pouvoirs |
|---|---|---|
| Tick de simulation (`Updater.TickSimulation`) et arrêt du temps (`GameTime.IsTimeStopped`) | Les effets avancent juste après chaque tick du jeu et sont gelés pendant Time stop. | tous |
| Gravité propre de chaque slime (accélération, modificateur, chute maximale, niveaux spatiaux), et ses vitesses de course et de saut (`maxSpeed`, `jumpStrength`) | Prédiction des trajectoires de Fatum (gravité), seuils de bris de Verre (les trois). | Fatum, Verre |
| Contour des plateformes (rectangles arrondis `StickyRoundedRectangle`, dont le jeu repère les points par une fraction du tour, convertie par le pont en abscisse curviligne, avec leur normale) | Les fronts de Contour, les fantômes au sol de Fatum et les cercles de craie de Soleil vivent dans le repère du contour : ils suivent une plateforme qui rebondit, tourne ou est poussée. | Contour, Fatum, Soleil |
| Sol d'un slime (plateforme attachée, normale, position et vitesse le long du contour) | Qui est « posé » et où. C'est aussi la transition « vient de se poser » que juge Verre, et le décollage forcé d'une cible de Carambole. | tous |
| Vitesse d'un slime (décollage du sol, `selfImposedVelocity`, `externalVelocity`) et vitesse au sol (`groundedSpeed`) | Projections et chocs. La vitesse au sol sert à arrêter une bille qui garde ses appuis. | Contour, Carambole |
| Formes de capacité natives (`SlimeController.isInAbility`, forme lue par `GetActivePlayerCollision`) | Un corps en Dash, Roll, Rock, Drill, Meteor… est vu à la position et à la vitesse de sa forme. Il n'est jamais « posé », les pouvoirs n'écrivent pas sa vitesse, mais il peut être tué. | tous |
| Mort native (`killPlayer`) et invulnérabilité (`IsInvulnerable`) | Toutes les morts, avec crédit au lanceur. Le jeu peut refuser une mort, et le pouvoir en tient compte. | Fatum, Soleil, Verre |
| Objets libres (`BoplBody` des couches « item », « Projectile » et « LethalTerrain », hors objets fixés à une plateforme) | Objets soulevés par Contour, objets frappés par Carambole (classe « item » seulement). | Contour, Carambole |
| Minuteries des emplacements de capacité | Remboursement des ratés, cooldown différé de Carambole. | tous |

### 2.3 L'espace laissé libre, et ce que Bopl² en fait

Les idées évidentes sont déjà prises par l'écosystème de mods : portails, échange de position, retour dans le temps,
gravité inversée, bouclier miroir, glace, glu, aimants, trampoline, vent, etc. Elles ont été exclues d'office.
L'analyse a relevé cinq axes encore inexplorés. Quatre d'entre eux ont donné un pouvoir de Bopl², et le cinquième
pouvoir ouvre un axe nouveau :

| Axe libre (analyse native) | Réponse de Bopl² |
|---|---|
| Lire l'élan plutôt que la position : aucun pouvoir ne cible la trajectoire future d'un bopl | **Fatum** : le fantôme est la position future, et c'est elle qui est frappée. |
| La surface des plateformes comme milieu de propagation : les bopls marchent sur tout le contour, mais rien ne voyage le long du contour | **Contour** : une onde qui fait le tour de la plateforme, murs et dessous compris. |
| Les collisions entre corps : les bopls se traversent sans conséquence | **Carambole** : un vrai choc élastique, avec transfert de quantité de mouvement. |
| Des règles temporaires lisibles, du type « qui bouge meurt » | **Soleil !** : une règle globale de quelques secondes, sans aucun objet ajouté. |
| Courber l'espace sans attirer | Non retenu : Coriolis (§ 3.4). |
| *Axe nouveau* : la matière de l'arène et la vitesse d'impact | **Verre** : le terrain devient le piège, et le contre-jeu consiste à maîtriser sa vitesse. |

---

## 3. La phase de concepts

### 3.1 Méthode

- **Brief.** Cinq pouvoirs exceptionnels, faciles à apprendre et difficiles à maîtriser, émergents, cohérents avec
  la physique de Bopl, équilibrés par le risque et le contre-jeu, lisibles en une fraction de seconde, et pas cinq
  variantes d'attaque. Chaque designer a reçu le même contexte : la liste des natifs, la liste des concepts déjà
  pris par des mods (l'originalité était un critère dur), les hooks techniques éprouvés et les contraintes (pas de
  test en jeu possible, déterminisme, clones, Revive, Time stop, 2 à 4 joueurs, jeu en ligne).
- **Génération.** Quatre designers indépendants ont travaillé chacun sous un angle : *temps-espace*,
  *physique-matière*, *social-mental* et *systèmes-chaînes*. Chacun a proposé 7 concepts, soit **28 concepts**.
  Chaque concept décrit sa mécanique chiffrée, ses usages, ses situations émergentes, son contre-jeu, sa marge de
  maîtrise, sa lisibilité et une esquisse d'implémentation.
- **Jury.** Trois juges indépendants, aux profils volontairement opposés :
  - **J1, joueur compétitif** (2 000 h de Bopl Battle). Il rejette ce qui est frustrant, illisible ou sans
    contre-jeu.
  - **J2, producteur de party games.** Il cherche le rire, les histoires émergentes, le chaos à quatre et la
    lisibilité dès la première partie.
  - **J3, ingénieur gameplay sceptique.** Il doit livrer sans tester en jeu, pénalise tout ce qui repose sur des
    hooks fragiles et vérifie l'originalité de chaque concept contre la liste des concepts pris.
- **Notation.** Chaque juge a noté chaque concept de 1 à 10 sur dix critères : originalité, profondeur mécanique,
  potentiel de synergie (avec les natifs et entre pouvoirs), contre-jeu, lisibilité, maîtrise, spectacle visuel,
  faisabilité technique (avec les hooks éprouvés), intérêt multijoueur, rejouabilité. Cela donne un total sur 100
  par juge et sur **300 pour le panel**. Chaque juge a aussi nommé un **défaut rédhibitoire** pour chaque concept et
  recommandé un ensemble de cinq pouvoirs, avec sa justification.
- **Décision.** Le lead designer a fait la sélection finale à partir des totaux, des défauts nommés, des ensembles
  recommandés et de la **couverture du set** : des rôles différents, et un risque technique compatible avec
  l'absence de test en jeu.

Ensembles recommandés par les juges :

| Juge | Cinq recommandés |
|---|---|
| J1 (compétitif) | Fatum, Verre, Carambole, Décrochage, Sursis |
| J2 (party game) | Soleil !, Sursis, Fatum, Carambole, Contour |
| J3 (ingénieur) | Fatum, Contour, Soleil !, Coriolis, Verre |

Voix : Fatum 3 ; Soleil !, Contour, Carambole, Verre et Sursis 2 chacun ; Décrochage et Coriolis 1 chacun.

### 3.2 Les 28 concepts

Le *point fort* est le ou les critères les mieux notés par le panel (sur 30). Le *défaut rédhibitoire* résume les
défauts nommés par les juges. Les concepts retenus sont en gras.

| Rang | Concept (angle) | Pitch | Total /300 (J1/J2/J3) | Point fort principal | Défaut rédhibitoire |
|---|---|---|---|---|---|
| 1 | **Soleil ! (Un, deux, trois)** (social) | Comptez jusqu'à trois et ouvrez l'Œil : quiconque bouge pendant qu'il regarde meurt, vous compris. | **229** (72/80/77) | lisibilité 28 ; synergie, spectacle et multijoueur 25 | Un « fige-toi ou meurs » global de 2,7 s qui coupe le rythme de tout le salon. Un projectile déjà en vol devient inesquivable. L'ancrage des cercles aux plateformes sort des hooks éprouvés. |
| 2 | **Fatum (Dead Reckoning)** (temps) | Chacun près de moi voit le fantôme de l'endroit où son élan le portera dans 1,2 s ; qui est encore sur son fantôme au glas meurt. | **227** (76/74/77) | faisabilité 27 (9/9/9), originalité 25, synergie 25, contre-jeu 25 | Un joueur attentif l'esquive en se décalant d'environ un slime. Seul, c'est un bouton « bouge ! » : sa létalité vient des combos. |
| 3 | **Contour (Surface Ripple)** (temps) | Frappez votre plateforme : une onde fait le tour de son contour et projette tout ce qui touche la surface. Sautez-la ou surfez-la. | **218** (70/73/75) | lisibilité 25, contre-jeu 24, synergie 24 | Non létal et esquivé par un saut. Sa valeur dépend de la proximité de l'eau. Le trope « sauter l'onde de choc » est connu (originalité 17). |
| 4 | **Carambole (Billiard Ball)** (physique) | Pendant 4 s vous êtes une bille : ce que vous percutez prend votre élan, et vous vous arrêtez net. | **216** (72/73/71) | lisibilité 24, maîtrise 24 | Il ne crée pas d'énergie : sans source de vitesse (Dash, Engine, Roll), il ne fait presque rien. Il exige un contact, et la portée des éjections dépend d'une décroissance native qu'on ne peut régler qu'à l'aveugle. |
| 5 | Dohyo (social) | Défiez un ennemi en combat de sumo : personne d'autre ne peut vous tuer, et qui sort du cercle meurt. | 215 (73/70/72) | lisibilité 24, synergie 23 | L'anneau est en coordonnées monde et ignore le terrain (un saut au bord tue). L'immunité contre les autres exige d'annuler des morts natives. Même rôle que Soleil et Verre, et symétrique en 1v1. |
| 6 | Cliché (Snapshot) (temps) | Prenez une photo : pendant 3 s, chaque ennemi cadré laisse une copie de verre là où il était, et briser la copie tue son propriétaire. | 213 (71/71/71) | originalité 24, synergie 24, multijoueur 24 | Il faut classer à l'aveugle tous les agents létaux natifs (flèches plantées, grenades au repos, Tesla, Beam), et chaque erreur donne une mort inexplicable. Miroir de Fatum (faisabilité 14). |
| 7 | Négatif (Inversion Dome) (systèmes) | Un dôme en négatif photo : dedans, les armes ne tuent pas, mais toucher une surface tue. | 211 (70/72/69) | originalité, synergie, spectacle 24 | Deux règles inversées à lire en 0,5 s. Il faut annuler chaque mort par arme, cause par cause, ce qui est invérifiable sans le jeu (faisabilité 13). Recoupe Soleil. |
| 8 | Décrochage (Unbolt) (physique) | Déboulonnez une plateforme : elle plonge vers l'eau, puis son ressort la ramène et catapulte ceux qui sont dessus. | 208 (73/69/66) | spectacle 24, meilleur télégraphe | Repose sur la dynamique native des ressorts autour d'une ancre déplacée (dépassement, contact entre plateformes, écrasement), intestable. Très dépendant de l'arène (faisabilité 16). |
| 9 | Sursis (Reprieve) (temps) | Sous ma cloche, la mort est en retard : qui est tué a 1,5 s pour tuer son tueur, et s'il y parvient, il vit. | 204 (69/74/61) | originalité 23, multijoueur 23 | Il faut annuler une mort native puis la ré-émettre plus tard : effets de bord, Revive, dangers continus qui retuent. Brouille aussi « un coup, une mort » (faisabilité 15). |
| 10 | **Verre (Vitrify)** (physique) | Changez une plateforme en verre : y tomber est sans danger, mais qui y est projeté plus vite qu'il ne pourrait jamais tomber éclate. | **203** (69/61/73) | synergie 25 (chaque recul natif devient une menace), faisabilité 24 | Le seuil létal est invisible : la victime ne distingue pas un impact mortel d'un impact sûr (lisibilité 15). |
| 11 | Joute (Jousting Lists) (systèmes) | Dans la lice, quand deux bopls se percutent, le plus rapide gagne et le plus lent meurt. | 200 (67/66/67) | faisabilité 23 | Recoupe les mods Deadly Dash et Deadly Roll. Les contacts sont rares et les seuils de vitesse, invisibles, seraient réglés à l'aveugle. |
| 12 | Carambole (Billiard Chalk) (systèmes) | Craie en cercle : les objets craiés se percutent comme des billes et transmettent élan et craie à ce qu'ils touchent. | 197 (68/66/63) | synergie 25, spectacle 24 | Des cascades illisibles sur des dizaines d'objets natifs qui ont leurs propres contrôleurs. Doublon plus fragile du n° 4 (faisabilité 13, lisibilité 14). |
| 13 | Coriolis (physique) | Un champ tournant : tout ce qui le traverse se courbe ; ce qui est rapide s'incurve, ce qui est lent fait demi-tour. | 196 (61/64/71) | maîtrise 23, faisabilité 23 | La courbure dépend de la vitesse, donc les trajectoires de sortie sont imprévisibles d'un coup d'œil. Il serait perçu comme un vortex ou un puits de gravité, déjà pris (lisibilité 14). |
| 14 | Témoin (Witness Eye) (systèmes) | Suspendez un œil : le prochain joueur qui tue dans son champ est happé jusqu'à lui. | 196 (72/64/60) | originalité 23 ; contre-jeu et faisabilité 22 | Il ne se déclenche qu'après une mort, or en 1v1 une mort termine la manche. Il expire souvent sans servir (multijoueur 15). |
| 15 | Bobine (Gauss Coil) (physique) | Un anneau-bobine dans les airs : ce qui le traverse dans un sens ressort presque deux fois plus vite, dans l'autre sens il est freiné. | 190 (60/62/68) | faisabilité 25, lisibilité 23 | Un anneau de vitesse de jeu de course : un multiplicateur sans verbe propre, trop petit (3,75 u) pour s'en servir en plein chaos (originalité 13). |
| 16 | Hallali (Tripwire Rally) (systèmes) | Tendez un fil : quand un ennemi le rompt, tous les objets libres proches foncent vers ce point. | 189 (62/64/63) | synergie 22, contre-jeu 22 | Sa force dépend du bric-à-brac présent près du fil, et un saut suffit à l'éviter. |
| 17 | La Balance (social) | Montez sur la balance avec un ennemi : dans 2,5 s, le plus bas des deux meurt. | 188 (66/59/63) | faisabilité 29, lisibilité 27 | La géométrie de l'arène décide du verdict : depuis le haut, c'est une mort quasi gratuite (profondeur 13). |
| 18 | Étau (Vice) (physique) | Refermez deux plateformes face à face comme un étau : qui est pris entre elles est écrasé. | 186 (67/60/59) | lisibilité 22, spectacle 22 | Il faut deux plateformes alignées à moins de 10 u, ce qui est rare, et l'écrasement entre plateformes n'est pas vérifié. |
| 19 | Statu Quo (temps) | Un dôme où le temps s'écoule à la vitesse de vos mouvements : immobile, tout rampe ; un pas, et tout repart. | 184 (61/67/56) | maîtrise 22 | Le lanceur doit rester immobile (une cible facile), le contrôle inversé est illisible pour les victimes, et il faut réécrire les positions à chaque tick. Proche d'un « gel en dôme ». |
| 20 | Recul (Third-Law Ring) (systèmes) | Dans l'anneau de pression, tout ce que vous lancez vous repousse. | 183 (58/61/64) | contre-jeu 22 | Une propulsion par recul proche du « rocket hop » déjà pris, inutile contre les kits sans objets, avec une détection heuristique des objets lancés. |
| 21 | Saccade (Stop-Motion) (temps) | Une lampe stroboscopique : dans sa bulle, le monde tourne à environ 3 images/s et tout saute d'image en image. | 182 (58/59/65) | originalité 27, spectacle 24 | L'implémentation la plus fragile du lot (téléporter tous les corps à chaque battement), un ressenti de lag réseau et une scène illisible (faisabilité 7, lisibilité 10). |
| 22 | Ostracon (social) | Un vote de 2 s : chacun pointe quelqu'un, et le bopl le plus désigné est exilé. | 180 (56/62/62) | originalité 27, faisabilité 27 | Les « votes » sont les visées de combat, donc les verdicts sont accidentels. Toujours à égalité en 1v1, et c'est une exécution non physique (synergie 12). |
| 23 | Ricochet (Skipping Stones) (physique) | Pendant 6 s, l'eau mortelle fait des ricochets : ce qui la frappe vite et à plat rebondit. | 178 (53/64/61) | originalité 22, spectacle 22 | Rarement déclenché (la plupart des noyades sont des chutes raides). Global et symétrique, il sauve souvent l'ennemi. |
| 24 | Sursis (Reprieve Hourglass) (systèmes) | Dans la zone du sablier, mourir laisse 2 s pour tuer ; réussir vaut la grâce. | 178 (53/65/60) | synergie 21 | Doublon plus faible du n° 9 (pas de second coup, n'importe quelle mort gracie), avec la même fragilité de mort différée. |
| 25 | Cadran (Sundial) (temps) | Plantez un cadran : dans son cercle, les capacités se rechargent trois fois plus vite. | 175 (55/61/59) | faisabilité 24 | Un bonus passif sans verbe ni spectacle (spectacle 8), qui récompense le camping. |
| 26 | Wanted (Prime) (social) | Mettez une prime sur une tête : qui la prend gagne une vie, mais si la cible tient 6 s, elle l'empoche. | 175 (54/62/59) | lisibilité 21 | En 1v1, tuer la cible termine la manche. Les vies bonus font boule de neige. |
| 27 | Bouc émissaire (Scapegoat) (social) | Marquez l'ennemi d'à côté : pendant 4 s, tout coup qui devrait vous tuer le tue à votre place. | 171 (55/59/57) | originalité 20 | Une quasi-invincibilité conditionnelle (concept déjà pris), avec une redirection de mort non vérifiée. |
| 28 | Pacte (social) | Une trêve avec un ennemi : aucun des deux ne peut tuer l'autre, sauf en le percutant dans le dos. | 157 (51/56/50) | originalité 22 | L'orientation d'un bopl rond n'est qu'un drapeau gauche ou droite, donc les coups « dans le dos » seraient aléatoires. 7 s de blocage en 1v1 (lisibilité 11). |

### 3.3 Profil détaillé des dix premiers (sommes des trois juges, sur 30 par critère)

| Concept | Orig. | Prof. | Syn. | C.-jeu | Lisib. | Maîtr. | Spect. | Faisab. | Multi. | Rejou. | Total |
|---|---|---|---|---|---|---|---|---|---|---|---|
| **Soleil !** | 24 | 21 | 25 | 22 | **28** | 20 | 25 | 19 | 25 | 20 | **229** |
| **Fatum** | **25** | 21 | 25 | **25** | 24 | 21 | 16 | **27** | 22 | 21 | **227** |
| **Contour** | 17 | 21 | 24 | 24 | 25 | 21 | 21 | 23 | 22 | 20 | **218** |
| **Carambole** | 20 | 21 | 23 | 21 | 24 | **24** | 21 | 21 | 21 | 20 | **216** |
| Dohyo | 22 | 21 | 23 | 20 | 24 | 21 | 20 | 22 | 22 | 20 | 215 |
| Cliché | 24 | 22 | 24 | 19 | 21 | 22 | 22 | 14 | 24 | 21 | 213 |
| Négatif | 24 | 22 | 24 | 20 | 19 | 22 | 24 | 13 | 22 | 21 | 211 |
| Décrochage | 19 | 21 | 23 | 22 | 23 | 20 | 24 | 16 | 21 | 19 | 208 |
| Sursis | 23 | 22 | 22 | 20 | 17 | 21 | 20 | 15 | 23 | 21 | 204 |
| **Verre** | 20 | 20 | **25** | 18 | 15 | 20 | 21 | 24 | 21 | 19 | **203** |

Ce qui ressort :

- Les quatre premiers ont des totaux très proches (216 à 229) et des profils complémentaires. Soleil ! domine en
  lisibilité, Fatum en faisabilité et en contre-jeu, Contour est le plus équilibré, Carambole a la meilleure maîtrise
  des quatre.
- Des rangs 5 à 9, quatre concepts sur cinq ont une faisabilité de 13 à 16. Ces quatre-là, comme l'immunité de
  Dohyo, dépendent d'un mécanisme que le jury jugeait intestable sans le jeu : annuler une mort native (Sursis,
  Négatif, Dohyo), classer tous les agents létaux (Cliché) ou s'appuyer sur la dynamique des ressorts de plateforme
  (Décrochage).
- Verre a la plus faible lisibilité (15) et le plus faible contre-jeu (18) du groupe, mais la meilleure synergie
  (25, à égalité avec Soleil ! et Fatum) et une faisabilité de 24.

### 3.4 Sélection finale et justification

**Le set retenu : Contour, Fatum, Soleil !, Carambole, Verre.** Ce sont les quatre premiers du classement, plus le
dixième.

| Pouvoir | Rang | Rôle dans le set | Réponse demandée à la victime |
|---|---|---|---|
| Contour | 3 | contrôle de terrain, déplacement, tremplin | être en l'air au passage de l'onde |
| Fatum | 2 | finisseur offensif, contrôle des trajectoires | changer de trajectoire |
| Soleil ! | 1 | règle globale, jeu de lecture et de groupe | ne plus bouger |
| Carambole | 4 | mobilité et défense (frein d'urgence), éjection | ne pas être le corps lent du choc |
| Verre | 10 | piège de terrain, contrôle de zone | maîtriser sa vitesse d'arrivée |

**Pourquoi ces cinq.**

- **Soleil !** (1er, 229) a la meilleure lisibilité du panel (28/30). La règle est connue de tous (« 1, 2, 3,
  soleil ! »), c'est la pièce centrale du jeu de groupe, et elle lie aussi le lanceur. Le jury a relevé trois
  risques : la taxe de tempo globale, les morts des corps en l'air et les projectiles préchargés, et l'ancrage des
  cercles aux plateformes. Ce que fait le code : un seul Œil peut exister à la fois sur l'arène, le cooldown est de
  15 s, et les cercles sont collés au contour des plateformes par la même API d'abscisse curviligne que les slimes au
  sol (pas de lecture de pose de plateforme). Les morts en l'air et les projectiles préchargés font partie de la
  règle (§ 4.3 et § 6.4).
- **Fatum** (2e, 227) est le seul concept retenu par les trois juges, avec une faisabilité de 9/9/9. C'est le
  finisseur offensif, avec un contre-jeu exemplaire : la menace est lisible et l'esquive coûte peu. Sa faiblesse
  (seul, il demande juste de bouger) est assumée : sa valeur est dans les combos (Contour, Carambole, reculs natifs).
  La correction demandée par J3 a été adoptée : le fantôme d'une cible au sol suit le contour de la plateforme.
- **Contour** (3e, 218) occupe le terrain. « Sauter la vague » se lit immédiatement et donne des rires dès la
  première partie. Le fait qu'il ne tue pas est assumé, puisque c'est un déplacement. J1 craignait que les fronts
  s'éteignent avant de se rejoindre sur les grandes plateformes : l'implémentation supprime la durée maximale, et les
  fronts se rejoignent toujours.
- **Carambole** (4e, 216) est le seul frein d'urgence du set et un outil d'éjection qui ne crée presque pas
  d'énergie : la vitesse doit venir du joueur. Il a été préféré à sa variante « craie » (12e), un doublon plus
  bruyant et plus fragile.
- **Verre** (10e, 203) a été préféré à Dohyo, Cliché, Négatif et Décrochage pour la **couverture du set**. C'est le
  seul pouvoir qui transforme l'arène elle-même en piège, avec un contre-jeu fondé sur la maîtrise de la vitesse, et
  il est techniquement robuste (faisabilité 24, la meilleure des rangs 5 à 10). Sa faiblesse, un seuil invisible
  (lisibilité 15), est compensée dans le code par trois retours : un « tink » à chaque contact, une fissure quand on
  approche du seuil, et une traînée scintillante sur tout corps assez rapide pour briser le verre.

Le set respecte aussi la contrainte posée par J3. Aucun des cinq ne dépend de l'annulation d'une mort native, aucun
ne fige des positions à chaque tick, et aucun ne déplace l'ancre d'une plateforme. Ils n'utilisent que des lectures
de positions et de vitesses, des écritures de vitesse, des raycasts et la mort native.

**Pourquoi les plus forts des rejetés l'ont été.**

| Concept | Rang | Raison du rejet |
|---|---|---|
| **Sursis** | 9 (2 voix) | Rejeté malgré le soutien de J1 et J2. Annuler une mort native puis la ré-émettre plus tard est trop risqué sans test en jeu. Un danger continu (ligne Tesla, trou noir, contact persistant) tuerait deux fois. Les effets de bord natifs d'une mort annulée (disparition des projectiles, Revive, détection de fin de manche) sont inconnus. Il brouille aussi la règle « un coup, une mort ». |
| Dohyo | 5 | L'anneau en coordonnées monde ignore le terrain. L'immunité contre les autres joueurs exige le même mécanisme fragile d'annulation de mort. Il occupe le rôle « le recul devient létal », déjà tenu par Soleil et Verre, et il est faible en 1v1. |
| Cliché | 6 | Miroir de Fatum (passé contre futur). Il exige de classer de façon fiable tous les agents létaux natifs (faisabilité 14). |
| Négatif | 7 | Deux règles inversées à lire en même temps, une annulation des morts cause par cause (faisabilité 13), et un recoupement avec Soleil. |
| Décrochage | 8 (1 voix) | Il dépend de la dynamique native des ressorts autour d'une ancre déplacée, impossible à valider sans le jeu, et de la géométrie de l'arène (faisabilité 16). |
| Coriolis | 13 (1 voix) | Une lisibilité de 14 : la courbure dépend de la vitesse de chaque corps, et il serait perçu comme un puits de gravité (espace déjà pris). |

### 3.5 Du concept au code : ce qui a changé

Les fiches de la section 4 décrivent l'implémentation, pas le concept. Écarts notables :

| Pouvoir | Dans le concept | Dans le code |
|---|---|---|
| Contour | Fronts à 13,5 u/s ; projection 22 + 4 u/s ; crête 35 u/s | Fronts à 24 u/s ; projection 24 + 7 u/s ; crête 38 u/s |
| Contour | Durée maximale de 2,5 s : sur une grande plateforme, les fronts s'éteignaient sans se rejoindre | Plus de durée maximale : les fronts se rejoignent toujours et la crête a toujours lieu |
| Contour | Le lanceur pouvait être touché par ses propres fronts | Les fronts épargnent tous les corps du lanceur (lui et ses clones). Seule la crête le projette. |
| Contour | Traitements particuliers prévus pour les mines, les Tesla et les flèches plantées | Une règle générique : tout objet libre lent (≤ 6 u/s) proche d'un front est soulevé. Les objets fixés aux plateformes sont exclus par le pont. |
| Fatum | Cooldown 9 s ; parabole simple ; fantôme au sol en ligne droite | Cooldown 8 s ; intégration tick par tick avec la traînée native ; fantôme au sol le long du contour |
| Fatum | — | Ajouts : la prédiction s'arrête à la surface de l'eau ; le compte à rebours est suspendu pendant le regard de Soleil |
| Soleil ! | Cooldown 12 s | Cooldown 15 s ; un seul Œil à la fois (un second appel rate, avec 1 s de recharge) ; le cercle d'un corps invulnérable le suit |
| Carambole | Cooldown 8 s ; choc parfaitement élastique | Cooldown 7 s (toujours compté depuis la fin du statut) ; restitution 1,1 |
| Carambole | Objets frappables : grenades et tout corps libre non létal | Seuls les objets de la classe « item » du pont |
| Carambole | « Break shot » pendant Time stop (chocs mis en attente) | Non implémenté : pendant Time stop, la bille est gelée comme tout le reste |
| Carambole | — | Ajout : un second appui met fin au statut plus tôt |
| Verre | Seuil = 1,25 × le paramètre de chute maximale ; avertissement dès 0,9 × | Seuil = 1,18 × l'impact le plus rapide que les mouvements propres du slime produisent contre la face touchée (vraie vitesse terminale maxFall − a sur un dessus, saut contre un plafond, le plus grand de la course et du saut contre un mur, une combinaison sur un coin), avec un plancher de 20 u/s ; fissure dès 1,04 × |
| Verre | Vitesse d'impact relative à la plateforme (« piège du recul » : une plateforme projetée sur un slime le brise) | Non implémenté : seule la vitesse propre du slime compte |
| Verre | Les flèches se brisent sur le verre | Non implémenté |
| Verre | — | Ajout : traînée d'avertissement sur les corps assez rapides pour briser le verre |

---

## 4. Fiches des cinq pouvoirs

### 4.0 Règles communes aux cinq pouvoirs

- **Instantanés.** Un appui, quand l'emplacement est prêt, crée une commande traitée dans le tick du jeu. Il n'y a
  pas de charge, et le lanceur n'est pas immobilisé. Les cinq pouvoirs s'utilisent au sol comme en l'air.
- **Visée.** Verre est le seul pouvoir visé. Il utilise le vecteur de visée du joueur, ou la direction dans
  laquelle le slime regarde si la visée est nulle.
- **Raté remboursé.** Quand un pouvoir n'a rien sur quoi agir, il ne fait rien et l'emplacement redevient prêt après
  un court délai (1 à 1,5 s) au lieu du cooldown complet. Un signal visuel et sonore atténué l'indique.
- **Morts.** Toujours par le chemin natif, créditées au propriétaire de l'effet. Un corps est tué au plus une fois
  par tick, tous effets confondus. Le jeu peut refuser une mort (invulnérabilité, etc.) : chaque pouvoir traite alors
  la cible comme ayant survécu.
- **Corps.** Les effets voient tous les corps présents : joueurs et clones (Duplicator), y compris un corps dans une
  forme de capacité native (Dash, Roll, Rock, Drill, Meteor…). Ce dernier est vu à la position et à la vitesse de sa
  forme : il n'est jamais « posé », les pouvoirs n'écrivent pas sa vitesse (c'est le jeu qui le déplace), mais il
  peut être tué. Un corps mort, même en attente de résurrection, n'est pas vu. Ce que devient un corps absent un
  moment est précisé dans chaque fiche. Rapport à l'équipe : Fatum ne cible que les ennemis, alors que Contour,
  Soleil, Carambole et Verre touchent aussi les coéquipiers (voir chaque fiche).
- **Time stop.** Pendant l'arrêt du temps natif, aucun effet Bopl² n'avance ni n'agit. Un pouvoir lancé pendant
  l'arrêt est créé tout de suite (Fatum choisit alors ses cibles et calcule leurs fantômes, Verre choisit sa
  plateforme), mais son effet n'avance qu'à la reprise.
- **Ordre.** Les effets avancent dans leur ordre de création, juste après le tick du jeu. Quand un pouvoir écrit
  une vitesse (projection, choc), l'instantané des slimes est relu avant l'effet suivant, et la vitesse écrite est
  retenue jusqu'à la fin du tick. Une fois tous les effets passés, Verre note l'état de fin de tick avec ces
  vitesses écrites : il juge donc un corps projeté de la même façon, quel que soit l'ordre des effets. Le résultat
  est identique chez tous les pairs.
- **Fin de manche.** Au chargement de niveau (changement de manche, redémarrage, retour au menu), tous les effets se
  terminent en silence, et les particules et sons en cours sont effacés.
- **Pas d'objet physique.** Les effets (ondes, fantômes, Œil, statut de bille, vitre) ne sont pas des objets du
  jeu. Rien ne peut les bloquer, les avaler ou les repousser. Seuls les corps qu'ils déplacent ou tuent interagissent
  avec le reste du monde.
- **Disponibilité.** Les cinq pouvoirs sont ajoutés, dans un ordre fixe, à la liste maîtresse des capacités du jeu.
  Ils sont marqués comme offensifs et utilisables en l'air. Tout ce qui lit cette liste (sélection, choix entre les
  manches, Random, capacités lâchées, salons en ligne) peut donc les proposer. Ce comportement n'a pas été vérifié en
  jeu.

---

### 4.1 Contour

#### Nom et fantasme

*Contour* désigne le pourtour de la plateforme. Le fantasme : frapper le sol comme une peau de tambour. La
plateforme se met à onduler, une bosse verte court sur tout son tour, murs et dessous compris, chasse ceux qui s'y
tiennent, puis jaillit en geyser de l'autre côté, là où les deux fronts se rejoignent. « Sautez-la ou surfez-la. »

#### Identité visuelle

- **Palette (vert)** : clair `#b8f5cf`, base `#3fcf86`, profond `#1b7a52`, écume `#f4fff8`. La poussière reprend le
  gris-lilas des plateformes.
- **Icône** : une dalle de pierre arrondie sur laquelle une grande vague verte déferle vers la droite, crête
  d'écume enroulée vers l'avant, suivie de deux traits de vitesse.
- **Activation** : un éclair bref, un anneau de choc aplati le long de la surface (la frappe s'étale de côté, pas
  vers le haut), de la poussière soulevée des deux côtés et des éclats projetés. Léger tremblement de caméra.
- **Anticipation** : la bosse elle-même. Chaque front est une bosse verte d'environ 0,55 u de haut qui suit le vrai
  contour, avec une crête claire et une traînée qui s'amenuise derrière elle. Elle est visible longtemps avant
  d'arriver. La boucle sonore monte en hauteur à mesure que les fronts avancent. Près de la crête, la bosse se tasse
  un peu.
- **En cours** : deux bosses qui se poursuivent en sens opposés, avec des gouttes d'écume projetées vers l'avant.
- **Impact (projection)** : une étoile d'écume s'ouvre sous le corps projeté, avec un anneau et une traînée verte
  qui suit l'arc de projection. Les objets reçoivent une version plus petite.
- **Crête** : un geyser vertical aux antipodes du point d'impact. Trois jets, puis une pluie de gouttes et un anneau
  d'éclaboussure.
- **Disparition** : les fronts s'éteignent dans la crête et la boucle sonore s'arrête en fondu. Un raté produit un
  petit nuage de poussière sous le lanceur.
- **Son** (famille : membrane, sol, caoutchouc) : `contour_slam` (activation), `contour_ripple` (boucle),
  `contour_fling` (projection), `contour_crest` (crête), `contour_fizzle` (raté).

#### Fonctionnement exact

1. **Choix de la plateforme.**
   - Si le lanceur est au sol, sur n'importe quelle face de sa plateforme (dessus, mur, plafond), c'est cette
     plateforme qui est frappée, au point du contour situé sous lui.
   - Sinon, un rayon part de son centre, verticalement vers le bas, sur **7,5 u** (5 largeurs de slime). La première
     plateforme touchée est frappée, au point touché.
   - Si aucune plateforme n'est trouvée, le pouvoir rate et l'emplacement est prêt après **1 s**.
2. **Deux fronts** partent du point d'impact dans les deux sens, à **24 u/s** le long du contour (plus vite que la
   marche à 19 u/s, moins vite qu'un dash). Ils vivent dans le repère de la plateforme (abscisse curviligne) : ils
   passent les coins, les murs et le dessous, et suivent la plateforme si elle rebondit, tourne ou est poussée. Le
   périmètre est relu à chaque tick.
3. **Projection des slimes.** À chaque tick, un front balaie l'intervalle de contour qu'il vient de parcourir,
   élargi de **±0,55 u** : le front fait donc 1,1 u de large. Tout corps **posé sur cette plateforme** dont la
   position sur le contour est balayée est projeté. Sa vitesse est remplacée par **24 u/s selon la normale de la
   surface + 7 u/s dans le sens de propagation** (≈ 25 u/s au total), et il est décollé du sol.
   - Chaque corps n'est atteint que par le front venu de son côté du point d'impact, et au plus une fois par ce
     front.
   - Les corps du joueur lanceur (lui et ses clones) sont ignorés par les fronts. Les coéquipiers ne le sont pas.
   - Un corps en l'air, ou posé sur une autre plateforme, n'est jamais touché par un front.
4. **Projection des objets.** À chaque tick, autour du point de surface de chaque front, sur un rayon de **1,4 u**,
   tout objet libre plus lent que **6 u/s** est soulevé : vitesse **18 u/s selon la normale + 5 u/s tangentiels**,
   au plus une fois par onde. Les objets plus rapides (projectiles en vol) passent sans être touchés.
5. **Crête.** Chaque front s'arrête quand il a parcouru *(périmètre / 2 − 1,2 u)*. La crête éclate alors aux
   antipodes du point d'impact. Tout corps posé sur la plateforme à moins de **1,75 u** (1,2 + 0,55) des antipodes,
   le lanceur et ses clones compris, est projeté à **38 u/s selon la normale**. L'onde se termine.
6. **Durée de l'onde** : *(P/2 − 1,2) / 24* s pour un périmètre P. Cela donne ≈ 0,20 s pour P = 12 u, ≈ 0,37 s pour
   20 u, ≈ 0,78 s pour 40 u et ≈ 1,2 s pour 60 u.

#### Conditions d'activation

- Être au sol sur une plateforme, ou avoir une plateforme à 7,5 u ou moins à la verticale sous soi.
- Aucune cible n'est nécessaire : l'onde part même sur une plateforme vide.

#### Interactions (joueurs, environnement, objets)

- **Joueurs** : les ennemis et les coéquipiers posés sur la plateforme sont projetés. Le lanceur et ses clones ne
  sont touchés que par la crête. La projection n'est pas une mort : elle touche aussi les corps invulnérables.
- **Environnement** : l'onde fonctionne sur toute plateforme en rectangle arrondi, sur toutes ses faces. Un slime
  qui marche sur un mur ou un plafond est projeté selon la normale de cette face, donc vers le vide s'il est au
  plafond. Contour ne tue jamais lui-même : le danger, c'est l'endroit où la projection vous envoie (eau, zones
  mortelles, autres pouvoirs).
- **Objets** : les objets libres lents sont soulevés, et les projectiles en vol ignorés. Les objets fixés à une
  plateforme sont exclus par le pont, mais la liste exacte des objets natifs concernés n'est pas vérifiée.

#### Limites et cooldown

- **Cooldown 7 s.** Un raté coûte 1 s.
- Une plateforme par onde. Chaque corps est projeté au plus une fois par front, plus éventuellement une fois par la
  crête.
- Rien n'empêche plusieurs ondes de coexister (plusieurs lanceurs, ou la même plateforme frappée deux fois) : elles
  sont indépendantes.
- Non létal.

#### Contre-jeu

- **Être en l'air quand le front passe.** Le front fait 1,1 u de large et avance à 24 u/s : il ne « touche » un
  point du contour que pendant ≈ 0,05 à 0,07 s (selon le pas du tick). Un saut lancé dans la fraction de seconde
  qui précède son arrivée suffit.
- **On ne le distance pas en marchant** (19 u/s contre 24 u/s), et on ne peut pas le traverser au sol.
- Changer de plateforme, ou rester en l'air (Engine, Grappling hook…).
- Près des antipodes, quitter la zone de crête (±1,75 u) ou sauter au moment de l'éruption.

#### Usages avancés

- **Géométrie du périmètre.** La crête (38 u/s) éclate toujours à l'opposé du point d'impact, le long du contour.
  On choisit donc où frapper pour qu'elle tombe sous la cible : frapper le dessus au centre met la crête au milieu
  du dessous, frapper un coin du dessus la met au coin opposé du dessous.
- **Débusquer ceux qui marchent dessous.** Un slime accroché au dessous ou à un mur est projeté vers l'extérieur,
  c'est-à-dire vers l'eau ou le vide.
- **Frappe aérienne.** En l'air, on frappe la plateforme jusqu'à 7,5 u sous soi sans avoir à s'y poser.
- **Point idéal de la crête.** Les fronts couvrent la plateforme jusqu'à 0,65 u des antipodes. Un corps plus proche
  des antipodes ne reçoit que la crête (38 u/s, contre 24 u/s pour un front). Selon l'alignement des ticks, cette
  zone va jusqu'à ≈ ±1,1 u. Les corps du lanceur, que les fronts épargnent, reçoivent la crête dans toute la zone de
  ±1,75 u. C'est un super-saut pour un clone placé là. Un coéquipier, que les fronts projettent, ne reçoit la crête
  que dans la zone de ≈ ±0,65 à 1,1 u. Le lanceur lui-même n'y arrive à temps que
  sur de très petites plateformes, puisqu'il marche moins vite que les fronts.
- **Préparer un combo.** Une cible projetée devient balistique et prévisible : c'est le moment de lancer Fatum
  (§ 4.2). Sous le regard de Soleil, la projection elle-même tue (§ 4.3).
- **Déloger les objets au repos** (une mine posée, une grenade qui roule) pour les renvoyer dans les airs, si le jeu
  les expose comme objets libres (non vérifié).

#### Cas limites

- **La plateforme disparaît** (Blink gun, trou noir…) : l'onde est annulée, sans crête.
- **Très petite plateforme** (périmètre ≤ ≈ 3,4 u, soit 2 × (1,2 u + un tick de parcours de 0,48 u)) : la crête
  éclate dès le premier tick.
- **Le lanceur meurt** : l'onde continue, car elle ne dépend pas de lui.
- **Clones** : les fronts épargnent tous les corps du joueur lanceur, et chaque clone ennemi est projeté séparément.
- **Corps invulnérable** : projeté quand même (ce n'est pas une mort).
- **Corps qui retombe sur la plateforme** après avoir été projeté : le même front ne le reprend pas. S'il atterrit de
  l'autre côté du point d'impact, l'autre front peut le projeter, et il peut aussi recevoir la crête.
- **Corps près du point d'impact** : à moins de ≈ 1 u (0,55 u de demi-largeur + un tick de parcours), il est
  projeté dès le tick du lancer. C'est sans réaction possible, mais non létal.
- **Plateforme qui rebondit ou tourne** : l'onde et la crête suivent la plateforme, puisque tout est exprimé en
  abscisse curviligne.
- **Time stop** : l'onde est gelée et reprend où elle en était. **Fin de manche** : effacée.

#### Interactions avec les 4 autres pouvoirs Bopl²

| Avec | Interaction |
|---|---|
| **Fatum** | **Contour puis Fatum** : la cible projetée est balistique, et son fantôme tombe sur son point d'atterrissage. Il ne lui reste que le contrôle en l'air ou une capacité pour s'en écarter. **Fatum puis Contour** : la projection change la trajectoire de la cible, qui sort en général de son fantôme. C'est un mauvais ordre pour l'attaquant, mais un sauvetage possible pour le coéquipier d'une cible marquée, puisque Contour projette les coéquipiers. |
| **Soleil !** | Pendant le regard, chaque corps projeté sort de son cercle et il est pris. Le lanceur de Contour, que ses fronts épargnent, ne bouge pas quand il frappe : il peut donc lancer Contour pendant le regard, sauf s'il se trouve dans la zone de crête. Le crédit de ces morts revient au lanceur de Soleil. Pour que les fronts arrivent pendant le regard, il faut frapper juste avant ou pendant le regard (le regard commence 1,5 s après l'appel). |
| **Carambole** | La crête (38 u/s) est la meilleure source de vitesse pour une bille (la vôtre si vous êtes dans la zone de crête, ou celle d'un coéquipier). Un ennemi projeté contre une bille immobile lui transmet son élan : la bille repart, l'ennemi s'arrête. |
| **Verre** | Sur une plateforme vitrifiée, les corps projetés à 24 u/s retombent au plus à leur vitesse terminale, donc sans danger. Les fronts ne peuvent jamais briser du verre : leur projection (25 u/s au total, 24 u/s selon la normale) reste sous tous les seuils (≈ 30 u/s sur un dessus, ≈ 35,4 u/s contre un mur ou un plafond). La crête le peut : en envoyant un slime du dessous vers une vitre jusqu'à ≈ 11 u plus bas, en projetant un slime d'un mur vers un mur de verre en face (sans limite de distance dans le modèle de gravité, mais la décroissance native du recul horizontal n'est pas connue), ou contre un plafond de verre presque au contact, atteint dès le tick qui suit la crête (≈ 0,7 u de montée du centre ; au tick suivant, ≈ 34 u/s ne font qu'une fissure). Toutes ces distances sont des estimations (§ 4.5). |

#### Interactions avec les pouvoirs natifs

| Natif | Interaction | Fiabilité |
|---|---|---|
| Time stop | L'onde est gelée avec le monde. | code |
| Blink gun, Black hole (plateforme avalée) | Plateforme disparue : l'onde est annulée sans crête. | code (si la plateforme quitte bien la liste du jeu) |
| Bow, Grenade, explosions (plateformes poussées) | L'onde suit la plateforme poussée ou qui rebondit. | code |
| Platform (plateforme créée) | Elle peut être frappée si c'est un rectangle arrondi natif. | non vérifié |
| Mine, Grenade au repos, Smoke | Soulevées si le jeu les expose comme objets libres lents. | non vérifié |
| Spike, Tesla coil, flèches plantées | Ignorés s'ils sont fixés à la plateforme. | non vérifié |
| Engine, Grappling hook, Dash en l'air | Un corps en l'air est hors d'atteinte. | code |
| Gust, Push, Macho throw | Suites naturelles sur une cible projetée (aucune règle spéciale). | code |
| Duplicator | Les clones du lanceur sont épargnés par les fronts, chaque clone ennemi est projeté. | code |
| Growth / Shrink ray | La vitesse de projection ne dépend pas de la taille. | code |
| Rock, Roll, Drill, Dash, Meteor (formes de capacité) | Un corps dans une forme de capacité n'est jamais « posé » pour le pont : ni les fronts ni la crête ne le projettent. | code (détection de la forme non vérifiée) |

---

### 4.2 Fatum

#### Nom et fantasme

*Fatum* : « le destin » en latin. Le fantasme est celui de la navigation à l'estime retournée contre l'ennemi. Un
gong résonne, et chaque ennemi proche voit son propre fantôme à l'endroit où son élan le mènera dans 1,2 s. Quand la
cloche sonne, ceux qui n'ont rien changé rejoignent leur destin. Le message est simple : « change ce que tu fais ».

#### Identité visuelle

- **Palette (violet)** : clair `#e4dcff`, base `#9b82ff`, profond `#4b33b5`, accent bronze `#d9a441`.
- **Icône** : un petit fantôme de slime en pointillés au bout d'une trajectoire en arc pointillé, sous une cloche de
  bronze.
- **Activation** : un gong. Une onde annulaire violette s'étend jusqu'au **rayon exact de l'impulsion** (10,5 u),
  puis un écho en pointillés. La portée est montrée, pas suggérée.
- **Marque** : pour chaque cible, une volute part du corps vers son destin, et un fantôme translucide apparaît à cet
  endroit (apparition `OutBack`). Les yeux du fantôme regardent le slime vivant. Une ligne pointillée relie la cible
  à son fantôme le long de la trajectoire prédite, avec des tirets qui avancent vers le fantôme. Le cercle exact de
  frappe (rayon du slime) est dessiné autour du fantôme.
- **Anticipation** : un anneau-diaphragme à six lames se referme de trois rayons jusqu'au cercle de frappe, de plus
  en plus vite, pendant 1,2 s. Un arc de bronze indique le temps restant, et la boucle sonore accélère. Pendant le
  regard de Soleil, l'anneau prend une teinte dorée et vibre, les tirets s'arrêtent et la boucle descend.
- **Impact (frappe)** : le glas sonne. Le fantôme se colle au corps, avec un éclair violet et blanc, quatre éclats en
  croix (le « clac » du destin), un anneau, un hit-pause visuel de 2 images et un tremblement de caméra.
- **Disparition (esquive)** : le fantôme se dissipe en fumée violette, avec un souffle montant.
- **Son** (famille : métal inharmonique, cloche, gong) : `fatum_gong`, `fatum_mark`, `fatum_pulse` (boucle),
  `fatum_toll`, `fatum_strike`, `fatum_escape`, `fatum_fizzle`.

#### Fonctionnement exact

1. **Impulsion.** À l'appui, une impulsion est centrée sur le corps du lanceur, avec un rayon de **10,5 u**
   (7 largeurs de slime). La sélection est instantanée : un ennemi qui entre dans le rayon après coup n'est pas
   marqué, et un ennemi marqué qui en sort reste marqué.
2. **Cibles.** Chaque corps **ennemi** dont le centre est dans le rayon, clones ennemis compris, jusqu'à
   **16 corps**. Un ennemi est un corps d'un autre joueur et d'une autre équipe. Le lanceur, ses clones et ses
   coéquipiers ne sont jamais marqués, ni les projectiles et les objets.
3. **Raté.** Sans aucune cible, l'emplacement est prêt après **1,5 s**.
4. **Le fantôme** est la position prédite de la cible dans **1,2 s** si elle ne fait rien. Il est calculé une seule
   fois, au lancer, puis reste visible pendant tout le compte à rebours.
   - **Cible au sol** : le fantôme glisse le long du contour de sa plateforme, à sa vitesse au sol actuelle
     × 1,2 s, et à la même hauteur au-dessus de la surface. Il peut passer les coins et faire le tour de la
     plateforme. Il est collé à la plateforme et la suit si elle rebondit ou tourne. Pour une cible immobile, le
     fantôme est sur elle.
   - **Cible en l'air** : la trajectoire est intégrée tick par tick avec la gravité propre du slime, telle que le
     jeu l'applique (on retire `a`, puis on applique la traînée verticale `a / maxFall`). La vitesse horizontale est
     conservée. La trajectoire est balayée contre les plateformes, par segments jointifs de 3 ticks.
     - Si un atterrissage est prévu, le fantôme se colle au point d'atterrissage (centre à un rayon de la surface)
       et suit ensuite la plateforme.
     - Si la trajectoire passe sous la surface de l'eau, le fantôme est fixé à ce point.
     - Sinon, il est fixé dans le monde.
   - **Ce qui n'est pas modélisé** : la décroissance native du recul, le contrôle en l'air, la poussée (Engine) et
     les attractions (Black hole). Le fantôme est la promesse affichée de la règle, pas une reproduction du moteur.
   - Le tracé affiché utilise 12 points de la trajectoire prédite.
5. **Compte à rebours de 1,2 s.** Il est **suspendu tant que l'Œil de Soleil regarde** (§ 4.3). Pendant ce temps,
   les fantômes continuent de suivre leur plateforme.
6. **Glas.** Chaque cible encore vivante dont le centre est à **moins d'un rayon** de son fantôme est frappée. Le
   rayon pris en compte est son rayon actuel, ≈ 0,76 u. La mort est créditée au lanceur. Les autres cibles
   s'échappent. Si le jeu refuse la mort, la cible compte comme échappée. Seule compte la présence au glas : une
   cible absente à cet instant (morte, pas encore ressuscitée) est comptée comme disparue et n'est pas frappée,
   tandis qu'une cible absente un moment puis revenue avant le glas (même corps) reste marquée et est jugée
   normalement.

#### Conditions d'activation

- Au moins un corps ennemi à 10,5 u ou moins du lanceur au moment de l'appui.
- Utilisable en l'air comme au sol.

#### Interactions (joueurs, environnement, objets)

- **Joueurs** : seulement les ennemis (autre joueur et autre équipe), clones compris. Les corps invulnérables sont
  marqués, mais le jeu peut refuser leur mort au glas.
- **Environnement** : les plateformes portent les fantômes (au sol ou à l'atterrissage prévu). L'eau arrête la
  prédiction. Si une plateforme disparaît, le fantôme reste à sa dernière position dans le monde.
- **Objets** : aucun. Les objets ne sont ni marqués ni pris en compte, sauf les plateformes dans la prédiction.

#### Limites et cooldown

- **Cooldown 8 s.** Un raté coûte 1,5 s.
- 16 corps marqués au plus par impulsion. La sélection se fait une seule fois, au lancer.
- Plusieurs Fatum peuvent marquer la même cible : chaque marque a son fantôme et son glas, et elles sont
  indépendantes.
- Tuer le lanceur n'annule rien : les marques persistent.

#### Contre-jeu

- **S'écarter d'un rayon (≈ 0,76 u) de son fantôme avant le glas** : s'arrêter si l'on courait, bouger si l'on était
  immobile, se diriger en l'air, ou utiliser n'importe quelle capacité de mobilité. Le fantôme et le compte à
  rebours sont visibles dès la première image, et l'esquive coûte peu.
- Rester à plus de 10,5 u d'un porteur de Fatum.
- Créer une plateforme sur sa trajectoire pour atterrir plus tôt.
- Se méfier de la suite : la vraie menace est le recul (Gust, Push, Macho throw, Carambole) qui vous renvoie sur
  votre fantôme.

#### Usages avancés

- **Viser les corps engagés.** Une cible en vol balistique (projetée, lancée, en chute) ne peut presque plus changer
  sa trajectoire. Son fantôme est son point d'atterrissage, et il ne lui reste que le contrôle en l'air ou une
  capacité.
- **Diriger la fuite.** Un coureur lancé à 19 u/s a son fantôme ≈ 23 u plus loin sur le contour. Il l'esquive
  facilement, mais il doit s'arrêter ou faire demi-tour, donc fuir dans une direction connue. Le piège se prépare de
  ce côté-là.
- **Renvoyer sur le destin.** Après l'esquive, pousser la cible (Gust, Push, Carambole) vers son fantôme avant le
  glas.
- **Marques croisées.** Deux porteurs de Fatum (coéquipiers) peuvent superposer plusieurs fantômes sur une même
  cible, qu'elle doit esquiver tous.
- **Avec Soleil !** : geler la cible sur son fantôme (§ 4.3, combinaisons).
- **Petites plateformes.** Le fantôme fait le tour du contour. Sur une plateforme d'environ 23 u de périmètre, un
  coureur à pleine vitesse a son fantôme presque sur lui après un tour complet.

#### Cas limites

- **Le lanceur meurt** : les marques continuent, et une frappe reste créditée au lanceur.
- **La cible meurt avant le glas** (noyade, autre pouvoir) : absente au glas, elle n'est pas frappée. Si le même
  corps revient avant le glas (résurrection, si le jeu garde le corps), il reste marqué et il est jugé là où il est.
- **Cible dans une forme de capacité** (Dash, Roll, Rock…) : elle est marquée comme les autres. Son fantôme est
  prédit en l'air à partir de la position et de la vitesse de sa forme, et elle est jugée à la position de sa forme.
- **Cible invulnérable au glas** : la mort est refusée, et la cible compte comme échappée.
- **Clones ennemis** : chacun est marqué séparément, dans la limite de 16 corps.
- **Growth / Shrink ray pendant le compte** : le rayon de frappe est relu à chaque tick.
- **Plateforme qui rebondit, tourne ou est poussée** : un fantôme collé à elle la suit. Si elle disparaît, le
  fantôme reste à sa dernière position dans le monde.
- **Prédiction dans l'eau** : le fantôme est fixé à la ligne d'eau, et la cible se noie de toute façon si elle ne
  corrige pas sa trajectoire.
- **Une autre mort sur le même tick** (Soleil, Verre) : un corps n'est tué qu'une fois. Fatum le compte alors comme
  échappé.
- **Time stop** : le compte à rebours est gelé. **Regard de Soleil** : il est suspendu. **Fin de manche** : effacé.

#### Interactions avec les 4 autres pouvoirs Bopl²

| Avec | Interaction |
|---|---|
| **Contour** | Contour d'abord, Fatum ensuite : la cible projetée est balistique et son fantôme quasi certain. Dans l'ordre inverse, la projection fait en général sortir la cible de son fantôme. |
| **Soleil !** | Le regard **suspend le glas**. Une cible doit rester immobile pendant 1,2 s de regard, puis s'écarter de son fantôme dans le temps de compte à rebours qui lui reste. Ce reste vaut 1,2 s moins le temps écoulé entre Fatum et l'ouverture de l'Œil : lancé ≈ 1 s avant l'ouverture (≈ 0,5 s après l'appel de Soleil), Fatum ne laisse que ≈ 0,2 s après la fermeture. Une cible immobile dont le fantôme est sur elle doit enchaîner deux règles contraires : ne pas bouger pendant le regard, puis bouger aussitôt l'Œil fermé. Les deux ne s'appliquent jamais en même temps. Une cible qui bougeait au moment de Fatum doit s'arrêter pour le regard, ce qui l'éloigne en général de son fantôme. |
| **Carambole** | Une bille qui frappe une cible lui donne une trajectoire nette : c'est le moment de lancer Fatum. Un choc **après** Fatum fait en général sortir la cible de son fantôme. Pour une bille marquée par Fatum, tout choc (y compris le frein d'urgence) change sa trajectoire : c'est une évasion. |
| **Verre** | Une cible projetée vers une vitre et prédite pour y atterrir a son fantôme sur le verre. Si elle arrive assez vite, le verre la tue avant même le glas : la mort est créditée au lanceur de Verre, et la cible, absente au glas, n'est pas jugée par Fatum. Une cible qui ne fait que tomber sur la vitre ne se brise pas, et c'est Fatum qui la juge. |

#### Interactions avec les pouvoirs natifs

| Natif | Interaction | Fiabilité |
|---|---|---|
| Dash, Teleport, Blink-teleport, Grappling hook, Engine, Roll | Évasions : toute vraie variation de trajectoire de plus d'un rayon suffit. | code (pour la règle) |
| Platform | Une plateforme créée sur une trajectoire balistique fait atterrir plus tôt, donc hors du fantôme. | code (la prédiction est faite au lancer) |
| Gust, Push, Macho throw, Magnet gun | Renvoient une cible échappée sur son fantôme, ou, à l'inverse, poussent un allié marqué hors du sien. | code |
| Black hole | L'attraction n'est pas prédite : elle peut tirer une cible sur son fantôme ou l'en éloigner. | code |
| Growth / Shrink ray | Grandir agrandit le cercle de frappe, rétrécir le réduit (rayon relu à chaque tick). | code (si le rayon natif change) |
| Time stop | Le compte à rebours est gelé, mais le lanceur de Time stop, qui continue de bouger, peut quitter son fantôme. | code |
| Duplicator | Chaque clone ennemi a son propre fantôme, et un seul joueur doit sauver tous ses corps. | code |
| Revive | La frappe passe par la mort native, donc Revive s'applique normalement. Une cible morte puis ressuscitée avant le glas reste marquée si le jeu garde le même corps, et elle est jugée là où elle réapparaît. | non vérifié |
| Invisibility | Les fantômes et leur tracé partent de la vraie position du corps : ils révèlent un slime invisible (§ 6.4). | code (présentation) |

---

### 4.3 Soleil !

#### Nom et fantasme

*Soleil !* reprend le jeu d'enfants « 1, 2, 3, soleil ! », l'équivalent français de *Red Light, Green Light*. Trois
carillons, puis un grand Œil s'ouvre au-dessus de l'arène : tout slime qui bouge pendant qu'il regarde est pris, **le
lanceur compris**. C'est la seule règle du set qui s'applique à tout le monde en même temps.

#### Identité visuelle

- **Palette (or)** : clair `#fff1c2`, base `#ffc83d`, profond `#e07a1f`. L'iris prend la **couleur du lanceur**.
- **Icône** : un grand œil en amande ouvert, avec des rayons de soleil en guise de cils et une pupille sombre.
- **Activation et décompte** : un œil fermé apparaît en haut de l'écran (au centre, à 86 % de la hauteur de la vue).
  À chaque carillon (« un… deux… trois… »), il s'entrouvre un peu plus et un rayon s'ajoute. Les carillons montent
  do, mi, sol.
- **Anticipation** : le décompte lui-même (1,5 s). Pendant le regard, chaque cercle de craie vire au rouge quand son
  slime dépasse environ un tiers de la tolérance, et l'iris se tourne vers le slime le plus près de sortir de son
  cercle.
- **En cours (regard)** : l'œil s'ouvre d'un coup (`OutBack`), avec une brève lueur. Un cercle de craie dorée se trace
  en 0,3 s sous chaque corps. Son rayon vaut *rayon du slime + 0,75 u* : sortir visuellement du cercle, c'est être
  pris. Une note tenue, aiguë et douce, accompagne le regard.
- **Impact (pris)** : un faisceau doré relie l'œil au slime pris, avec un déclic d'obturateur, un anneau sombre qui
  se referme, un éclair blanc bref et local, et un tremblement de caméra.
- **Disparition** : la paupière tombe en 0,35 s et les cercles s'effacent en poussière dorée. Un raté produit une
  paupière atténuée et un carillon assourdi.
- **Son** (famille : célesta, cordes douces, obturateur) : `soleil_chime`, `soleil_open`, `soleil_gaze` (boucle),
  `soleil_caught`, `soleil_close`, `soleil_fizzle`.

#### Fonctionnement exact

1. **Appui.** Si un Œil est déjà actif sur l'arène, quel que soit son lanceur, l'appel rate et l'emplacement est
   prêt après **1 s**. Sinon l'Œil apparaît.
2. **Décompte (1,5 s)** : carillons à **0 s, 0,5 s et 1,0 s**.
3. **Ouverture (à 1,5 s).** Un cercle de craie est tracé sous **chaque corps vivant** : tous les joueurs, le lanceur,
   les coéquipiers et les clones, jusqu'à **32 corps**.
   - Un corps posé au sol a son cercle collé au contour de sa plateforme (abscisse curviligne et hauteur) : le
     cercle suit la plateforme si elle rebondit, tourne ou est poussée. **Seul le mouvement par rapport au sol
     compte.**
   - Un corps en l'air a son cercle fixe dans le monde.
   - Le tick de l'ouverture ne juge personne, puisque les cercles viennent d'être tracés là où sont les corps.
4. **Regard (1,2 s).** À chaque tick, tout corps dont le centre s'écarte de **plus de 0,75 u** (une demi-largeur de
   slime) du centre de son cercle est **pris** : il est tué, et la mort est créditée au lanceur de Soleil, même si la
   victime est le lanceur lui-même.
   - Un corps qui apparaît pendant le regard (clone, résurrection) reçoit un cercle là où il se trouve.
   - Le cercle d'un corps **invulnérable** le suit tant que dure la protection, puis reste où il est.
   - Si le jeu refuse une mort, le corps n'est pas marqué comme pris, et la règle est réappliquée au tick suivant.
5. Pendant tout le regard, **les comptes à rebours de Fatum sont suspendus**.
6. **Fermeture à 2,7 s** après l'appui.

#### Conditions d'activation

- Aucun autre Œil actif dans l'arène.
- Pas de cible ni de position requise : le pouvoir est global.

#### Interactions (joueurs, environnement, objets)

- **Joueurs** : tout le monde, sans distinction d'équipe. Une capacité qui ne déplace pas son utilisateur (viser,
  tirer, lancer, créer une plateforme) reste permise. **Être poussé, en revanche, fait sortir du cercle.**
- **Environnement** : les plateformes portent les cercles. Si une plateforme disparaît, le cercle reste à sa dernière
  position dans le monde, et le corps qui tombe est pris.
- **Objets** : aucun effet. Les projectiles continuent de voler et les objets de bouger.

#### Limites et cooldown

- **Cooldown 15 s**, compté depuis l'appui. Un raté (un autre Œil est actif) coûte 1 s.
- Un seul Œil à la fois sur toute l'arène.
- 32 corps surveillés au plus.
- Ni annulable ni arrêtable : il n'y a pas de second appui, et la mort du lanceur ne ferme pas l'Œil.

#### Contre-jeu

- **Se poser et s'immobiliser avant la fin du décompte** (1,5 s), loin de ce qui pourrait vous déplacer : porteurs
  de Gust, Push ou Carambole, trous noirs, indicateurs de Teleport, ondes de Contour.
- Garder les capacités qui ne déplacent pas : tirer et lancer restent permis.
- **Punir le lanceur** : il est soumis à la même règle, et une seule poussée sur lui pendant le regard le tue.
- Profiter d'une protection native : le cercle d'un corps invulnérable le suit.

#### Usages avancés

- **Prendre les corps en l'air.** Un corps en l'air à l'ouverture a son cercle fixé dans le vide. En tombant, il en
  sort en ≈ 0,14 s depuis l'immobilité (estimation), ce qui le condamne presque. L'Œil s'ouvre exactement 1,5 s
  après l'appel : il faut donc appeler de façon à surprendre les adversaires en plein saut.
- **Projectiles préchargés.** Une flèche, une grenade ou un missile lancé juste avant le regard ne peut pas être
  esquivé sans bouger, et bouger, c'est être pris.
- **Pousser pendant le regard.** Gust, Push, une onde de Contour ou un choc de Carambole qui déplace quelqu'un le
  fait prendre, et le crédit va au lanceur de Soleil. L'auteur de la poussée doit lui-même ne pas bouger.
- **Remise à zéro.** Il fige une poursuite perdue, laisse revenir ses cooldowns et force tout le monde à se poser.
- **Geler le destin.** Associé à Fatum (voir les combinaisons ci-dessous).

#### Cas limites

- **Le lanceur meurt** : l'Œil continue, et les prises restent créditées au lanceur.
- **Second Soleil !** (même lanceur ou un autre) pendant qu'un Œil est actif : raté, recharge de 1 s.
- **Clones et résurrections pendant le regard** : un cercle est tracé à l'apparition d'un nouveau corps. Un corps
  déjà surveillé qui disparaît un moment (mort, puis ressuscité sous le même corps) n'est pas jugé pendant son
  absence. À son retour, il retrouve son ancien cercle : protégé, le cercle le suit ; sinon, il est pris s'il
  réapparaît à plus de 0,75 u de son cercle. Un corps déjà pris reste ignoré jusqu'à la fin du regard.
- **Forme de capacité** (Dash, Roll, Rock, Drill, Meteor…) : le corps est jugé à la position de sa forme. Une forme
  qui bouge est prise.
- **Protection native** (apparition, états de capacité) : le cercle suit le corps, puis se fige quand la protection
  prend fin.
- **Plateforme qui rebondit ou tourne** : le cercle suit, et rester immobile sur elle est sûr. **Plateforme
  détruite** : le cercle se fige et le corps qui tombe est pris.
- **Corps en l'air à l'ouverture** : cercle fixe dans le monde, donc pris dès que l'écart dépasse 0,75 u.
- **Time stop** : décompte et regard gelés. Le lanceur de Time stop, qui continue de bouger, est jugé au premier tick
  après la reprise, par rapport à son cercle.
- **Plus de 32 corps** : les suivants ne sont pas surveillés.
- **Fin de manche** : l'Œil est effacé.

#### Interactions avec les 4 autres pouvoirs Bopl²

| Avec | Interaction |
|---|---|
| **Contour** | Sous le regard, l'onde est une arme : chaque corps projeté est pris. Le lanceur de Contour ne bouge pas en frappant et ses fronts l'épargnent : il est en sécurité, sauf dans la zone de crête. |
| **Fatum** | Le regard **suspend le glas**. La cible doit rester immobile pendant le regard, puis s'écarter de son fantôme dans le temps qui lui reste. Lancé ≈ 1 s avant l'ouverture de l'Œil, Fatum ne laisse que ≈ 0,2 s à la cible après la fermeture. |
| **Carambole** | Pour frapper, une bille doit bouger, donc pendant le regard elle est presque toujours prise, et sa cible aussi. Seule une « pichenette » qui laisse la bille à moins de 0,75 u de son cercle l'épargne, et la cible poussée est prise (voir la [matrice de synergies](SYNERGY_MATRIX.md), § 2.8). Avant le regard, un choc qui laisse la cible en l'air au moment de l'ouverture la condamne presque. |
| **Verre** | Pas d'interaction directe. Un corps immobile sur une vitre ne risque rien. Un corps qui s'y écrase pendant le regard bougeait déjà, donc il est pris par l'Œil. |

#### Interactions avec les pouvoirs natifs

| Natif | Interaction | Fiabilité |
|---|---|---|
| Gust, Push, Macho throw, Magnet gun | Déplacer quelqu'un pendant le regard le fait prendre (crédit au lanceur de Soleil). | code (règle) |
| Bow, Missile (pilotage), Grenade, Mine, Spike, Tesla coil, Platform, Beam, Smoke | Utilisables sans bouger, donc permis, à condition que la capacité ne déplace pas son utilisateur (recul, etc.). | non vérifié |
| Dash, Teleport, Blink-teleport, Grappling hook, Engine, Roll, Meteor, Drill | Elles déplacent leur utilisateur, qui est donc pris. | code (règle) |
| Black hole | L'attraction tire les corps hors de leur cercle. | code (règle) |
| Teleport (indicateur) | Un indicateur qui se résout pendant le regard déplace tout le monde autour de lui, et tous sont pris. | code (règle) |
| Blink gun | Effacer la plateforme sous un slime le fait tomber hors de son cercle. | code |
| Bow, explosions (plateformes poussées) | Sans danger : les cercles suivent la plateforme. | code |
| Time stop | Gel de l'Œil ; le lanceur de Time stop qui s'est déplacé est pris à la reprise. | code |
| Duplicator, Revive | Les nouveaux corps reçoivent un cercle à leur apparition. Un corps ressuscité qui garde son identité retrouve son ancien cercle (voir les cas limites). | code (identité du corps ressuscité non vérifiée) |
| Rock | Le pont voit le corps à la position de sa forme : une pierre immobile reste dans son cercle, une pierre qui roule ou tombe est prise, sauf si le jeu la déclare invulnérable. | code (détection de la forme et invulnérabilité non vérifiées) |
| Invisibility | Le cercle est tracé sous le slime invisible et le révèle (§ 6.4). | code (présentation) |

---

### 4.4 Carambole

#### Nom et fantasme

*Carambole* : la bille rouge du billard français, qui a donné « caramboler ». Le fantasme : devenir la bille de choc.
Pendant quelques secondes, tout ce que vous percutez emporte votre élan, et vous restez sur place. C'est du billard
en 2D, avec des coups pleins, des coups coupés et des masses, sans aucune énergie gratuite : la vitesse doit venir de
vous (course, chute, projection…) ou de celui qui vous fonce dessus.

#### Identité visuelle

- **Palette (ivoire et rouge)** : ivoire `#fffaf0`, `#efe6d2`, `#b9ab8c` ; rouge `#e8434f` ; craie bleue `#4f9fe0`.
- **Icône** : une bille ivoire brillante cerclée d'une bande rouge, avec trois points rouges (les charges), des
  traits de vitesse et une petite étoile d'impact.
- **Activation** : un anneau de craie se resserre sur le slime, suivi d'un anneau ivoire, et de la poussière de craie
  converge vers lui. Un crissement de craie et un « toc » de bille accompagnent l'activation.
- **En cours** : un halo ivoire vernis et une bande rouge autour du slime, avec un reflet net. **Un point rouge
  orbite par charge restante.** Une traînée bleu craie s'allonge avec la vitesse réelle au-delà de 3 u/s.
- **Anticipation** : la silhouette de la bille, impossible à manquer, et la traînée qui dit « je suis rapide ». Dans
  la dernière seconde, la bande et les points clignotent.
- **Impact (choc)** : une étoile blanche écrasée le long de la ligne de choc, un éclair et un anneau, de la poussière
  de craie bleue projetée dans la direction de sortie, et **une flèche rouge courte (≈ 2 u, 0,32 s) qui montre la
  direction de sortie de la cible**. La charge dépensée quitte son orbite. Les effets se figent 3 images (hit-pause
  purement visuel), la caméra tremble selon la vitesse, et le « clac » est plus grave quand le choc est rapide.
- **Disparition** : les points restants tombent et s'éteignent, le vernis s'estompe, et une bille roule jusqu'à
  l'arrêt dans le son.
- **Son** (famille : bois, ivoire) : `carambole_on`, `carambole_clack`, `carambole_off`.

#### Fonctionnement exact

1. **Appui.** Le lanceur devient une bille pendant **4 s** ou jusqu'à **3 chocs**. Le cooldown ne démarre pas encore.
2. **Détection.** À chaque tick, la bille est testée contre **tous les autres corps** : ennemis, coéquipiers et ses
   propres clones. Le test est balayé sur le dernier tick : il y a contact si les centres sont passés à moins de
   *r₁ + r₂ + 0,15 u* (≈ 1,67 u pour deux slimes standard) en se rapprochant, avec une **vitesse de rapprochement
   supérieure à 3 u/s** le long de la ligne des centres. Deux corps qui se chevauchaient déjà en début de tick
   comptent s'ils se rapprochent. Le test porte sur la vitesse relative : il se déclenche aussi quand c'est l'autre
   qui fonce sur la bille.
3. **Choc.** C'est une collision 2D le long de la ligne des centres, prise au premier contact :
   - les masses valent *échelle²* : Growth et Shrink ray comptent ;
   - le coefficient de restitution vaut **1,1**, légèrement au-dessus du choc parfaitement élastique (1), pour
     compenser la perte de vitesse que le jeu applique ensuite aux corps lancés ;
   - les composantes tangentielles sont conservées, si bien qu'un coup coupé fait partir la cible en biais ;
   - les vitesses de sortie sont plafonnées à **45 u/s**.
4. **Après le choc.**
   - La vitesse de la cible est remplacée. Si elle était au sol, elle repart avec au moins **7 u/s** selon la
     normale de son sol : elle décolle.
   - **Bille en l'air** : elle garde ce que le choc lui laisse. Contre une masse égale, de face, il lui reste
     −5 % de sa vitesse : elle s'arrête net. C'est le frein d'urgence.
   - **Bille au sol** : si sa vitesse restante est d'au plus 4 u/s, elle garde ses appuis, et sa vitesse au sol
     devient la composante de ce reste le long du sol : elle s'arrête presque net, puisqu'elle a donné son élan.
     Au-delà de 4 u/s, elle est décollée (elle a été percutée).
   - La paire est verrouillée **0,3 s**, et **une charge est consommée**.
5. **Objets.** Les objets de la classe « item » (ni projectiles ni dangers mortels) proches de la bille sont frappés
   selon la même règle, avec une masse de **0,35**.
6. **Formes de capacité.** Tant que la bille est dans une forme de capacité native (Dash, Roll, Meteor…), c'est le
   jeu qui la déplace : elle est suspendue (aucun choc, ni avec les corps ni avec les objets), mais son horloge de
   4 s continue. Elle reprend à la sortie de la forme. Un corps dans une forme n'est jamais percuté.
7. **Fin.**
   - 3 charges consommées ou 4 s écoulées : le **cooldown de 7 s démarre à cet instant**.
   - **Second appui** : la bille s'arrête tout de suite, et le cooldown de 7 s démarre avec cet appui.
   - **Mort du lanceur** (ou disparition du clone qui l'a lancée) : le statut s'arrête et le cooldown de 7 s démarre
     aussi. Un corps ressuscité revient donc avec l'emplacement en recharge, jamais avec une bille gratuite.

Repères de transfert, choc de face sur une cible immobile, selon la normale :

| Bille contre cible | La cible repart à | La bille garde |
|---|---|---|
| masses égales | 105 % | −5 % (arrêt net) |
| bille grandie (échelle 2) ou cible rétrécie (échelle 0,5) | 168 % | 58 % |
| objet « item » (masse 0,35) | ≈ 156 % | ≈ 46 % |
| bille rétrécie (0,5) contre cible normale | 42 % | −68 % (rebond) |
| deux corps égaux qui se foncent dessus à la même vitesse | chacun repart en arrière à 110 % | — |

#### Conditions d'activation

- Toujours. Il n'y a ni raté ni cible requise, au sol comme en l'air.

#### Interactions (joueurs, environnement, objets)

- **Joueurs** : tout corps touché, ennemi, coéquipier ou clone. Les corps invulnérables sont bousculés aussi (ce
  n'est pas une mort). La bille elle-même n'est pas protégée : les armes la tuent normalement.
- **Environnement** : Carambole ne tue jamais par lui-même. La mort vient de l'endroit où la cible est envoyée (eau,
  zones mortelles, Verre, autres pouvoirs).
- **Objets** : seulement la classe « item ». Les projectiles et les dangers (flèches, missiles, lignes et objets
  mortels) ne sont pas touchés et restent mortels.

#### Limites et cooldown

- **Cooldown 7 s, compté depuis la fin du statut.** Le cycle complet dure donc de 7 s (second appui immédiat) à
  11 s (statut gardé 4 s).
- 3 charges, 4 s, 45 u/s au plus, et 0,3 s avant qu'une même paire puisse se choquer à nouveau.
- Seuls les chocs **avec la bille** sont résolus : deux corps frappés ne se transmettent rien entre eux.
- Il ne crée presque pas d'énergie (restitution 1,1) : sans vitesse, pas de choc. Sous 3 u/s de rapprochement, rien
  ne se passe.

#### Contre-jeu

- **Ne pas être le corps lent du choc.** Celui qui arrive le plus vite le long de la ligne des centres donne son
  élan. Deux corps de même masse qui se foncent dessus repartent chacun en arrière.
- Sauter par-dessus, ou rester loin des bords et de l'eau tant que la bille est active.
- L'attaquer à distance (Bow, Missile, Grenade, Beam…), puisqu'elle n'est pas protégée.
- Faire dépenser ses charges sur des clones, des objets ou des coéquipiers, qui les consomment aussi.
- La bille est très visible : trois points rouges disent combien de chocs il lui reste.

#### Usages avancés

- **Sources de vitesse** : Engine, Grappling hook, une chute à la vitesse terminale (≈ 25 u/s, estimation), une
  projection native, ou la crête de Contour (38 u/s). Dash, Roll et Meteor sont des formes de capacité : la bille
  est suspendue pendant la forme et ne frappe qu'avec la vitesse qui lui reste à la sortie (non vérifié).
- **Coups coupés** : seule la composante normale se transmet. Un choc décentré envoie la cible en biais, tandis que
  la bille garde sa composante tangentielle et continue sa route.
- **Frein d'urgence** : projeté vers une zone mortelle, on percute un corps de même masse (ennemi, allié, clone) pour
  s'arrêter net. Un objet « item », trois fois plus léger, ne freine qu'à moitié.
- **Masse** : se grandir (Growth ray) ou rétrécir la cible (Shrink ray) fait partir la cible à 168 % en ne gardant
  que 58 % de sa vitesse.
- **Bille passive** : immobile, on attend celui qui fonce (projeté, lancé par Macho throw, en chute). Il s'arrête,
  et c'est la bille qui part. Un corps en Dash ou en Roll, dans sa forme de capacité, n'est pas percuté.
- **Sauvetage** : éjecter un allié hors de l'attraction d'un trou noir ou d'une trajectoire mortelle.
- **Gestion du cooldown** : le second appui arrête la bille et lance le cooldown plus tôt.

#### Cas limites

- **Le lanceur meurt**, ou le clone porteur disparaît : le statut s'arrête et le cooldown de 7 s démarre.
- **Forme de capacité** (Dash, Roll, Meteor…) pendant le statut : la bille est suspendue, son horloge continue, et
  elle reprend à la sortie de la forme.
- **Fin de manche** pendant le statut : il est effacé.
- **Time stop** : la bille est gelée, et ses 4 s ne s'écoulent pas pendant l'arrêt.
- **Cible au sol frappée vers le bas** : elle est quand même décollée (au moins 7 u/s vers l'extérieur de son sol).
  On ne peut donc pas l'enfoncer dans sa plateforme.
- **Bille au sol qui frappe et reste presque immobile** (≤ 4 u/s) : elle garde ses appuis, et sa vitesse au sol est
  ramenée à ce qui lui reste le long du sol.
- **Passage très rapide** à travers un corps en un seul tick : le test balayé le détecte quand même, avec le bon angle
  de choc.
- **Même paire** : pas de second choc avant 0,3 s.
- **Ses propres clones et ses coéquipiers** : ce sont des cibles valides, qui consomment des charges.
- **Deux billes qui se percutent** : la première créée résout le choc, et l'instantané des slimes est relu avant que
  la seconde n'avance. Si le jeu rapporte bien les nouvelles vitesses, la seconde voit deux corps qui s'éloignent et
  ne fait rien (non vérifié en jeu).

#### Interactions avec les 4 autres pouvoirs Bopl²

| Avec | Interaction |
|---|---|
| **Contour** | La crête (38 u/s) lance une bille à pleine vitesse. Une onde ennemie qui vous projette vous donne de l'élan (≈ 25 u/s) pour frapper. Un ennemi projeté contre une bille immobile lui transmet son élan. |
| **Fatum** | Frapper d'abord, Fatum ensuite : la cible a une trajectoire nette. Dans l'autre ordre, le choc libère la cible de son fantôme. Pour une bille marquée, n'importe quel choc est une évasion. |
| **Soleil !** | Sous le regard, frapper fait en général prendre la bille et sa cible, donc Soleil neutralise presque Carambole pendant 1,2 s (seule une pichenette de moins de 0,75 u épargne la bille). Avant le regard, laisser une cible en l'air au moment de l'ouverture la condamne presque. |
| **Verre** | C'est **la** combinaison létale. Une cible envoyée contre une vitre éclate si sa vitesse selon la normale dépasse le seuil de la face touchée : ≈ 30 u/s sur un dessus, ≈ 35,4 u/s contre un mur ou un plafond (estimations). Contre une masse égale, la bille doit arriver à ≈ 28,5 u/s vers un dessus, ≈ 33,7 u/s vers un mur ou un plafond (la cible repart à 105 %), ce que la marche (19 u/s) ne permet pas. Contre un mur, la traînée verticale ne freine pas la vitesse horizontale dans le modèle de gravité, mais la décroissance native du recul horizontal n'est pas connue. Attention : une bille percutée qui part vers une vitre peut éclater elle aussi. |

#### Interactions avec les pouvoirs natifs

| Natif | Interaction | Fiabilité |
|---|---|---|
| Engine, Grappling hook | Sources de vitesse pour frapper. | code (règle) |
| Dash, Roll, Meteor, Rock, Drill (formes de capacité) | Pendant la forme, la bille est suspendue et un corps transformé n'est pas percuté. Seule compte la vitesse qui reste à la sortie de la forme. | code (détection de la forme et vitesse de sortie non vérifiées) |
| Growth / Shrink ray | Les masses valent échelle² (voir le tableau de transfert). | code (si l'échelle native change) |
| Gust, Push | Une bille poussée vers le vide peut freiner en percutant un corps. | code (règle) |
| Macho throw | Un ennemi lancé contre une bille lui transmet son élan : c'est la bille qui part. | code (règle) |
| Bow, Missile, Grenade, Mine, Spike, Tesla coil, Beam | Non touchés, et toujours mortels pour la bille. | code (classes du pont) |
| Objets lâchés et autres objets libres | Frappables seulement s'ils sont de la classe « item » (couche du jeu). | non vérifié |
| Duplicator | Ses propres clones servent de cibles et de freins. | code |
| Black hole | Éjecter un allié hors de l'attraction. | code (règle) |
| Time stop | La bille est gelée : pas de « break shot ». | code |

---

### 4.5 Verre

#### Nom et fantasme

*Verre* : une plateforme se change en verre trempé pendant quelques secondes. On peut s'y poser, mais pas s'y
écraser. Le fantasme est celui du sol qui devient piège. Tomber n'est jamais dangereux, quelle que soit la hauteur.
Être projeté plus vite qu'on ne pourrait jamais tomber fait éclater le slime. Chaque recul natif devient une menace,
à l'endroit que le lanceur a choisi, et pour le lanceur aussi.

#### Identité visuelle

- **Palette (cyan)** : clair `#e6fbff`, base `#8fe3f5`, profond `#2f9fc2`, reflets `#ffffff`.
- **Icône** : une dalle de verre horizontale, comme une plateforme, avec deux reflets diagonaux et une étoile de
  fissure d'où partent des éclats.
- **Activation (vitrification)** : un front de givre cristallin parcourt la plateforme depuis le point visé, dans
  les deux sens, en 0,45 s. Ce front est **purement visuel** : toute la plateforme est du verre dès le tick du
  lancer. Une cascade cristalline montante accompagne l'animation.
- **En cours** : un voile cyan translucide, deux reflets diagonaux qui glissent lentement et un contour cristallin
  qui scintille.
- **Anticipation (avertissement)** : tout corps qui n'est pas posé sur la vitre (en l'air, ou sur une autre
  plateforme) et qui est **assez rapide pour briser le verre contre au moins une surface** (dessus, mur ou plafond)
  porte une traînée scintillante blanche et cyan. Un atterrissage proche du seuil laisse une **fissure** : une étoile de fissures
  dessinée au point de contact, qui reste jusqu'à la fin, avec un craquement sec.
- **Impact** : un contact sans danger fait une petite onde et un « tink ». En cas de **bris**, le slime éclate en
  éclats triangulaires de sa couleur, avec des éclats de verre clairs projetés le long de la surface, un éclair cyan
  local, un hit-pause visuel de 3 images et un fort tremblement de caméra.
- **Disparition** : dans la dernière seconde, les reflets et le contour clignotent. Puis le voile se retire du bord
  vers le centre en 0,4 s, et un glissando descend vers un « toc » de pierre. Un raté trace une ligne de points cyan
  le long de la visée, sur toute la portée.
- **Son** (famille : verre, cristal) : `verre_vitrify`, `verre_touch`, `verre_crack`, `verre_shatter`,
  `verre_revert`.

#### Fonctionnement exact

1. **Visée.** Un rayon part du centre du lanceur le long de la visée, sur **14 u** (≈ 9 largeurs de slime). La
   première plateforme touchée devient du verre pour **6 s**, y compris la sienne si l'on vise dedans. Sans
   plateforme touchée, le pouvoir rate et l'emplacement est prêt après **1 s**.
2. **Une vitre par exemplaire de la capacité.** Si une vitre de ce même emplacement est encore active, relancer la
   déplace : l'ancienne redevient de la pierre.
3. **État initial.** Les corps déjà posés sur la plateforme au moment du lancer ne sont pas jugés : ils ne « se
   posent » pas sur le verre.
4. **Jugement.** À chaque tick, un corps qui **vient de se poser** sur la vitre (posé sur cette plateforme ce tick-ci,
   pas au tick précédent) est jugé.
   - **Vitesse d'impact** : la composante de sa vitesse du tick précédent dirigée contre la surface, soit *−v · n*,
     où *n* est la normale du sol où il se pose. Seule la composante normale compte : arriver en rasant est sûr.
     La vitesse retenue est celle que la vitre a relevée à la fin du tick précédent, une fois tous les effets passés.
     Si un pouvoir a écrit une vitesse à ce corps pendant ce tick (crête de Contour, choc de Carambole), c'est cette
     vitesse qui est retenue, quel que soit l'ordre des effets : un corps projeté par la crête qui touche le verre dès
     le tick suivant est jugé à 38 u/s.
   - **Seuils propres à chaque slime et à chaque face.** Le code calcule *I(n)*, l'impact le plus rapide que les
     mouvements propres du slime peuvent produire contre une surface de normale *n* :
     - contre un dessus, la vitesse terminale de chute *T = maxFall − a* (le point fixe de la gravité et de la
       traînée natives) ;
     - contre un plafond, la vitesse de saut *J* (`jumpStrength`) ;
     - contre un mur, la plus grande de la vitesse de course (`maxSpeed`) et de *J* (un saut depuis un mur) ;
     - sur un coin arrondi, la combinaison des deux : *max(course ; J) × |nₓ|*, plus *T × n_y* si la normale monte
       ou *J × |n_y|* si elle descend.
   - Les seuils en découlent :
     - **bris** si l'impact est d'au moins **max(20 u/s ; 1,18 × I(n))** ;
     - **fissure** (avertissement) s'il est d'au moins **min(seuil de bris ; 1,04 × I(n))** ;
     - sinon, simple « tink ».
   - Avec les valeurs de repli (T ≈ 25,4 u/s, course 19 u/s, J = 30 u/s) : sur un dessus, bris à ≈ 30,0 u/s et
     fissure à ≈ 26,4 u/s ; contre un plafond ou un mur, bris à ≈ 35,4 u/s et fissure à ≈ 31,2 u/s ; sur un coin, le
     seuil de bris monte jusqu'à ≈ 46 u/s (coins du dessus) et ≈ 50 u/s (coins du dessous). Sur un niveau spatial
     (gravité divisée par deux, T ≈ 26,2 u/s), un dessus brise à ≈ 30,9 u/s et fissure à ≈ 27,2 u/s.
   - **Aucun mouvement propre n'est dangereux.** Une chute, quelle que soit sa hauteur, plafonne à T, sous le seuil
     de fissure d'un dessus. Un saut contre un plafond (au plus J) et une course ou un saut contre un mur restent
     sous le seuil de fissure de ces faces. Seuls les impacts « boostés » (projeté, lancé, dashé, percuté) peuvent
     tuer.
   - **Bris** : la mort est créditée au lanceur, et **personne n'est immunisé**, ni le lanceur ni ses coéquipiers. Si
     le jeu refuse la mort, le contact s'affiche comme une fissure (l'impact dépasse alors forcément le seuil de
     fissure).
5. **Avertissement.** À la fin de chaque tick, la vitre repère les corps qui ne sont pas posés sur elle (ou qu'un
   pouvoir vient d'en décoller) et dont la vitesse, vitesse écrite par un pouvoir comprise, pourrait les briser contre
   au moins une surface : hors de 1,18 fois la boîte de leurs vitesses naturelles (vers le bas au-delà de la chute
   terminale, de côté au-delà de la course ou du saut mural, vers le haut au-delà du saut) et au-dessus du plancher.
   Une chute terminale avec pleine dérive, un saut en courant ou un saut mural ne la portent jamais. Cette liste ne
   sert qu'à afficher la traînée d'alerte : un corps qui la porte ne brise que contre une surface qu'il frappe
   assez fort.
6. **Fin.** La vitre redevient pierre après 6 s. Si la plateforme disparaît, la vitre disparaît avec elle.

#### Conditions d'activation

- Une plateforme à 14 u ou moins le long de la visée (ou de la direction regardée si la visée est nulle).
- Utilisable en l'air comme au sol.

#### Interactions (joueurs, environnement, objets)

- **Joueurs** : tous les corps qui se posent sur la vitre, le lanceur, les coéquipiers et les clones compris.
- **Environnement** : toutes les faces de la plateforme (dessus, murs, dessous) sont en verre, chacune avec son
  seuil (point 4 ci-dessus). **Seule la vitesse
  propre du slime compte** : une plateforme qui rebondit ou est poussée contre un slime ne le brise pas.
- **Objets** : aucun effet. Les flèches, grenades et autres objets se comportent comme sur la pierre.

#### Limites et cooldown

- **Cooldown 9 s**, compté depuis le lancer, pour une vitre de 6 s : il reste au moins 3 s sans vitre entre deux
  lancers du même emplacement. Un raté coûte 1 s.
- Une vitre active par exemplaire de la capacité.
- 32 corps suivis au plus.
- Le seuil n'est pas affiché comme un nombre. Il est signalé par le « tink », la fissure et la traînée d'alerte.

#### Contre-jeu

- **Arriver lentement**, ou en rasant : seule la composante normale compte.
- Se tenir loin des vitres quand un adversaire a de quoi projeter (Gust, Push, Grenade, Macho throw, Carambole).
- **Lire sa propre traînée** : si vous scintillez, vous êtes assez rapide pour éclater. Freinez ou changez de cible
  d'atterrissage.
- Écouter les fissures : elles annoncent qu'on est passé près du seuil.
- Attendre 6 s, ou retirer la plateforme (Blink gun).

#### Usages avancés

- **Choisir la face.** Les sols de verre ont le seuil le plus bas (≈ 30 u/s), et les impacts vers le bas gardent
  leur vitesse longtemps : un corps lancé vers le bas à 38 u/s brise encore une vitre jusqu'à ≈ 11 u de chute du
  centre (estimation). Les plafonds sont les moins fiables : leur seuil est plus haut (≈ 35,4 u/s) et les impacts
  vers le haut perdent vite leur vitesse. Un corps lancé vers le haut à 38 u/s n'est au-dessus de ce seuil que
  pendant le premier tick : il ne brise qu'un plafond atteint dès le tick qui suit la projection, soit ≈ 0,7 u de
  montée du centre, et ne fait que le fissurer au tick d'après (≈ 1,3 u, estimations). Les murs ont le même seuil
  que les plafonds (≈ 35,4 u/s), mais les impacts latéraux ne subissent pas la traînée verticale. La décroissance
  native du recul horizontal n'est pas connue.
- **Verre + projection** : envoyer la cible sur la vitre avec un recul natif, un choc de Carambole (jusqu'à
  45 u/s) ou une crête de Contour.
- **Interdire une zone aux corps rapides** : une vitre sous un adversaire qui charge un Meteor, ou sur la route d'un
  Dash, si ces vitesses dépassent le seuil de la face touchée (non vérifié).
- **Sol sûr pour qui maîtrise sa vitesse** : marcher, sauter et tomber sur le verre reste sans danger.
- **Déplacer le verre** : relancer avant la fin déplace la vitre, ce qui n'arrive en pratique que si le cooldown est
  écourté par ailleurs.

#### Cas limites

- **Corps posés au lancer** : ils ne sont pas jugés tant qu'ils ne repartent pas pour se poser à nouveau.
- **Corps qui apparaissent** (clone, résurrection) : un nouveau corps n'est jamais jugé à son premier tick. S'il
  apparaît déjà posé sur la vitre, il n'est pas jugé tant qu'il ne repart pas pour se poser à nouveau, comme les
  corps posés au lancer.
- **Forme de capacité** (Dash, Roll, Rock, Drill, Meteor…) : un corps dans une forme n'est jamais posé, donc jamais
  jugé. La vitre relève à chaque tick la vitesse de sa forme : quand le slime, sorti de sa forme, se colle au verre,
  il est jugé avec la dernière vitesse relevée.
- **Coins arrondis** : le seuil combine les deux faces voisines. Au milieu de l'arrondi, il atteint ≈ 46 u/s (coins
  du dessus) ou ≈ 50 u/s (coins du dessous), au-dessus des 45 u/s au plus que donne un choc de Carambole
  (estimations).
- **Plusieurs vitres sur la même plateforme** (plusieurs lanceurs) : chacune juge, mais un corps n'est tué qu'une
  fois par tick. La plus ancienne tue, et la seconde affiche alors une fissure.
- **Le lanceur meurt** : la vitre reste jusqu'au bout de ses 6 s.
- **Corps invulnérable** : au-dessus du seuil de bris, la mort est refusée et le contact s'affiche comme une fissure.
  En dessous, le contact est jugé normalement (fissure ou « tink »).
- **Plateforme détruite** : la vitre disparaît.
- **Time stop** : la vitre est gelée (son âge n'avance pas). Un atterrissage pendant l'arrêt est jugé à la reprise,
  avec la vitesse que le corps avait avant l'arrêt.
- **Gravité modifiée** (niveau spatial, modificateur de gravité) : le seuil d'un dessus suit la vitesse terminale
  propre au slime, ceux des murs et des plafonds sa course et son saut, avec un plancher de 20 u/s.
- **Fin de manche** : la vitre est effacée.

#### Interactions avec les 4 autres pouvoirs Bopl²

| Avec | Interaction |
|---|---|
| **Contour** | Les fronts (24 u/s) ne brisent jamais le verre, et ceux qu'ils projettent retombent sans danger. La crête (38 u/s) peut envoyer un slime du dessous sur une vitre jusqu'à ≈ 11 u plus bas, projeter un slime d'un mur contre un mur de verre en face, ou briser un plafond de verre presque au contact (atteint en ≈ 0,7 u de montée), estimations. |
| **Fatum** | Une cible projetée vers une vitre et prédite pour s'y poser a son fantôme sur le verre. Si elle arrive assez vite, le verre la tue avant le glas. |
| **Soleil !** | Pas d'interaction directe : on ne s'écrase pas sur une vitre sans bouger. |
| **Carambole** | La combinaison létale du set : une bille assez rapide (contre une masse égale, ≈ 28,5 u/s vers un dessus, ≈ 33,7 u/s vers un mur ou un plafond) envoie sa cible éclater sur une vitre. À l'inverse, une bille percutée vers une vitre peut éclater elle-même. |

#### Interactions avec les pouvoirs natifs

| Natif | Interaction | Fiabilité |
|---|---|---|
| Gust, Push, Macho throw, Grenade (explosions) | Projettent les corps contre le verre. Ils tuent si la vitesse normale à l'impact dépasse le seuil de la face (≈ 30 u/s sur un dessus, ≈ 35,4 u/s contre un mur ou un plafond). | non vérifié (vitesses natives inconnues) |
| Dash, Engine, Roll, Meteor | Peuvent briser leur utilisateur, s'il arrive au-dessus du seuil. Un roulé le long du verre est tangentiel, donc sûr. Dash, Roll et Meteor sont des formes de capacité : le slime est jugé quand, sorti de sa forme, il se colle au verre, avec la dernière vitesse relevée sur sa forme. | non vérifié |
| Blink gun, Black hole | Plateforme retirée : la vitre disparaît. | code |
| Platform | Une plateforme créée peut être vitrifiée si c'est un rectangle arrondi natif. | non vérifié |
| Bow | Aucun effet particulier : les flèches se plantent comme d'habitude (les flèches qui se brisent ne sont pas implémentées). | code |
| Growth / Shrink ray | Seuils calculés à partir de la gravité, de la course et du saut propres au slime, si ces capacités les modifient. | non vérifié |
| Teleport | Un corps téléporté sur la vitre est jugé avec sa vitesse du tick précédent. | non vérifié |
| Duplicator, Revive | Un nouveau corps n'est pas jugé à son premier tick. | code |
| Time stop | Vitre gelée, jugement à la reprise. | code |

---

## 5. Équilibrage

### 5.1 Cooldowns et tempo

| Pouvoir | Cooldown | Raté | Durée de l'effet | Cycle | Létal ? | Qui est touché |
|---|---|---|---|---|---|---|
| Contour | 7 s | 1 s | (P/2 − 1,2) / 24 s, soit ≈ 0,4 s (P = 20 u) à ≈ 0,8 s (P = 40 u) | 7 s | non | corps posés sur la plateforme (sauf ceux du lanceur pour les fronts), objets lents |
| Fatum | 8 s | 1,5 s | 1,2 s (+ jusqu'à 1,2 s de suspension par Soleil) | 8 s | oui | ennemis à 10,5 u ou moins |
| Soleil ! | 15 s | 1 s | 2,7 s (1,5 s de décompte + 1,2 s de regard) | 15 s | oui | tout le monde |
| Carambole | 7 s après la fin | — | 4 s au plus, ou 3 chocs | 7 à 11 s | non | tout corps touché, objets « item » |
| Verre | 9 s | 1 s | 6 s | 9 s (au moins 3 s sans vitre) | oui | tout corps qui se pose sur la vitre |

Repères natifs : recharges de 2 à 12 s, effets ≤ 6 s. Les deux pouvoirs non létaux ont les cooldowns les plus courts
(7 s). Le seul pouvoir global, qui impose une pause à tout le salon, a le plus long (15 s), et un seul Œil peut
exister à la fois.

### 5.2 Profil de risque

| Pouvoir | Risque pour le lanceur | Engagement | Récompense |
|---|---|---|---|
| Contour | Faible. Les fronts l'épargnent, mais la crête le projette s'il est près des antipodes, et les coéquipiers sont projetés aussi. | Aucune immobilisation. | Déplacement garanti des corps posés qui ne sautent pas, jamais de mort directe. |
| Fatum | Faible à moyen. Il faut être à 10,5 u ou moins d'un ennemi, donc à sa portée. | Rien au lancer. 1,5 s perdues si l'impulsion est vide. | Une mort si la cible ne corrige pas sa trajectoire. Contre un joueur attentif, un déplacement forcé et prévisible. |
| Soleil ! | **Élevé.** Le lanceur est soumis à la règle, une seule poussée le tue, et toute mort est à son crédit… y compris la sienne. | Il doit être posé et immobile 1,5 s après l'appel, puis pendant 1,2 s. | Potentiellement plusieurs morts, et une remise à zéro de la partie. |
| Carambole | Moyen. Il faut aller au contact, à vitesse, sans protection contre les armes. Percutée, la bille part à la place de l'autre. | Jusqu'à 4 s de statut, puis 7 s. | Une éjection forte, ou un sauvetage (frein d'urgence). |
| Verre | Moyen. Le lanceur n'est pas immunisé, et la vitre peut tuer lui-même ou ses coéquipiers. | Une vitre, 6 s, et 9 s de cooldown. | Transforme les reculs (les siens, ceux des alliés ou des adversaires) en morts. |

### 5.3 Contre-picks attendus

| Contre… | Natifs efficaces | Pouvoirs Bopl² efficaces | Pourquoi |
|---|---|---|---|
| Contour | Engine, Grappling hook, Dash, Teleport, Platform | — | Être en l'air ou ailleurs au passage de l'onde. Carambole permet en plus de freiner une projection en percutant un corps. |
| Fatum | Dash, Teleport, Blink-teleport, Grappling hook, Engine, Platform, Time stop | Carambole (tout choc est une évasion), Contour (projeter un allié marqué hors de son fantôme) | Toute variation de trajectoire d'un rayon suffit. |
| Soleil ! | Les kits forts à l'arrêt (Bow, Missile, Grenade, Spike, Tesla coil, Mine) préchargés juste avant le regard ; Gust et Push pour punir le lanceur | Contour : pendant le regard, son lanceur reste légal et peut faire prendre le lanceur de Soleil s'il est posé sur sa plateforme (les autres morts restent créditées au lanceur de Soleil). | Ceux qui n'ont pas besoin de bouger gagnent, et le lanceur est vulnérable. |
| Carambole | Bow, Missile, Grenade, Beam ; Spike, Tesla coil, Mine sur sa route | Soleil ! (elle ne peut pas frapper sans bouger) ; Verre (une bille percutée vers une vitre éclate) | Elle exige contact et vitesse, et n'a aucune protection contre les armes. |
| Verre | Blink gun (retirer la plateforme), Platform (créer une autre surface), les kits sans recul | — | Il suffit de maîtriser sa vitesse. Le verre ne punit que les impacts boostés. |

### 5.4 Repères chiffrés

| Grandeur | Valeur | Source |
|---|---|---|
| Projection d'un front de Contour | 24 u/s normale + 7 u/s tangentielle, soit 25 u/s (≈ 80 % d'un saut natif) | `Tuning` |
| Crête de Contour | 38 u/s (≈ 1,3 saut natif) | `Tuning` |
| Temps pendant lequel un front « touche » un point | ≈ 0,05 à 0,07 s (front de 1,1 u à 24 u/s, plus un tick de parcours) | calcul |
| Distance à franchir pour échapper à Fatum | ≈ 0,76 u (un rayon de slime) | `Tuning` et rayon natif |
| Fantôme d'un coureur à 19 u/s | ≈ 23 u devant lui sur le contour | calcul |
| Tolérance de Soleil ! | 0,75 u entre centres | `Tuning` |
| Temps pour qu'un corps en l'air immobile sorte de son cercle | ≈ 0,14 s | estimation |
| Seuils de Verre | dessus : fissure ≈ 26,4 u/s, bris ≈ 30,0 u/s (spatial : 27,2 / 30,9) ; plafond ou mur : fissure ≈ 31,2 u/s, bris ≈ 35,4 u/s ; coins : bris jusqu'à ≈ 46 u/s (dessus) et ≈ 50 u/s (dessous) | estimation |
| Vitesse terminale de chute | ≈ 25,4 u/s, donc toujours sous le seuil de fissure d'un dessus | estimation |
| Saut natif contre un plafond de verre | 30 u/s au plus (≈ 26,7 u/s après un tick de gravité), sous le seuil de fissure d'un plafond (1,04 × la vitesse de saut ≈ 31,2 u/s) : simple « tink », même si le jeu rapporte encore les 30 u/s bruts | estimation |
| Montée ou chute du centre sur laquelle un corps lancé à 38 u/s peut encore briser le verre | vers le haut, contre un plafond : ≈ 0,7 u (premier tick seulement ; fissure jusqu'à ≈ 1,3 u) ; vers le bas, sur un dessus : jusqu'à ≈ 11 u (jugement avec la vitesse relevée à la fin du tick précédent, vitesse de projection comprise) | estimation |
| Vitesse d'approche d'une Carambole pour briser une cible de masse égale | ≈ 28,5 u/s vers un dessus (29,97 / 1,05), ≈ 33,7 u/s vers un mur ou un plafond (35,4 / 1,05) ; la cible repart à 105 % | calcul |

### 5.5 Leviers de réglage

Aucune valeur n'est réglable en configuration, pour préserver le déterminisme en ligne. Tout réglage passe par
`Tuning.cs` et une nouvelle version, identique pour tous les joueurs. Leviers prévus si les tests en jeu le
demandent :

| Symptôme possible | Levier | Précaution |
|---|---|---|
| Verre ne tue presque jamais (les reculs natifs restent sous ≈ 30 u/s sur un dessus, ≈ 35 u/s contre un mur ou un plafond) | baisser `Verre.ShatterFactor` (1,18) | Le facteur multiplie l'impact le plus rapide d'un mouvement propre (chute sur un dessus, saut contre un plafond, course ou saut contre un mur) : à 1 ou moins, ces mouvements pourraient briser le slime. Garder `ShatterFactor` au-dessus de 1, et `CrackFactor` entre 1 et `ShatterFactor`. |
| Verre tue trop | monter `ShatterFactor` ou `ShatterFloor` (20 u/s) | Le facteur relève aussi les murs et les plafonds (≈ 35,4 u/s aujourd'hui) : à partir de 1,27, la crête de Contour (38 u/s) ne les briserait plus. |
| Soleil ! fige trop le jeu | monter `Soleil.Cooldown` (15 s), raccourcir `Gaze` (1,2 s) | Le décompte (`Count`, 1,5 s) est la fenêtre de réaction : ne pas le raccourcir. |
| Soleil ! trop punitif pour les petits écarts | monter `Soleil.Tolerance` (0,75 u) | Un écart trop large rend la règle illisible. |
| Fatum trop facile à esquiver | monter `Fatum.StrikeRadiusScale` (1) ou `Delay` (1,2 s) | Plus le délai est long, moins la prédiction est fidèle (recul et contrôle en l'air ne sont pas modélisés). |
| Contour trop faible ou trop fort | `Contour.LaunchNormal` (24), `CrestLaunch` (38), `Speed` (24 u/s) | Garder `Speed` au-dessus de la marche (19 u/s), sinon on distance l'onde. |
| Carambole trop faible (décroissance native des vitesses) | monter `Carambole.Restitution` (1,1) ou `MaxOutSpeed` (45 u/s) | Au-delà de 1, chaque choc crée de l'énergie. |
| Carambole déclenché par accident | monter `MinClosingSpeed` (3 u/s), baisser `ContactSlack` (0,15 u) | — |

---

## 6. Limites connues

### 6.1 Ce qui a été vérifié, et ce qui ne l'a pas été

- **Vérifié** : la simulation des cinq pouvoirs est testée par des tests unitaires (xUnit, tous verts à la date de
  rédaction), contre un faux jeu. Ce faux jeu reproduit la gravité et la traînée natives, les atterrissages, les
  plateformes et les morts. Les tests couvrent le fonctionnement normal, les ratés, les morts, l'invulnérabilité, les
  plateformes mobiles, les corps qui apparaissent, les corps dans une forme de capacité, le gel par Time stop, la
  suspension de Fatum par Soleil et le déterminisme. Le plugin compile contre les signatures de l'API du jeu.
- **Non vérifié** : **rien n'a été testé dans Bopl Battle**, ni en local ni en ligne. L'environnement de
  développement n'avait pas accès au jeu. Le faux jeu est volontairement simple : les corps y sont des points, les
  plateformes des segments horizontaux, sans contour arrondi, sans ressort ni rotation, sans décroissance du recul et
  sans contrôle en l'air.

### 6.2 Comportements qui dépendent de détails natifs non vérifiés

| Détail natif | Ce qui en dépend |
|---|---|
| Valeurs et formule réelles de la gravité (`gravity_accel`, `gravity_modifier`, `gravity_maxFallSpeed`, division par deux sur les niveaux spatiaux) et pas du tick | Seuils de Verre, prédiction de Fatum, toutes les estimations de ce document |
| Vitesses réelles de course et de saut (`maxSpeed`, `jumpStrength`), et le fait qu'aucun mouvement natif ne les dépasse | Seuils de Verre contre les murs et les plafonds |
| Vitesses réelles des reculs natifs (Gust, Push, Macho throw, explosions, Dash, Meteor, Roll) | Si Verre est trop faible ou trop fort ; portée des combinaisons |
| Comportement d'un slime après une écriture de vitesse (décollage, `selfImposedVelocity` remplacée, `externalVelocity` remise à zéro, décroissance, reprise du contrôle) ou de vitesse au sol (`groundedSpeed`) | Sensation et portée des projections de Contour et des chocs de Carambole, arrêt d'une bille qui garde ses appuis |
| Sens de `IgnoreNextCooldown` et des minuteries d'emplacement | Remboursement des ratés ; cooldown différé et second appui de Carambole |
| `killPlayer` : quand il accepte ou refuse une mort, et l'effet de la cause de mort transmise (cause n° 0 : animation, statistiques) | Toutes les morts de Fatum, Soleil et Verre |
| Signification exacte de `IsInvulnerable` | Cercles de Soleil qui suivent les corps protégés |
| API de contour des plateformes (`Circumference`, positions locales lues comme une fraction du tour et converties en abscisse curviligne, normales) sur les plateformes qui rebondissent, tournent ou sont créées par Platform | Fronts de Contour, fantômes de Fatum, cercles de Soleil, choix de la vitre |
| Signe et sens de la vitesse au sol (`groundedSpeed`) | Direction du fantôme d'une cible au sol, arrêt d'une bille au sol |
| Classement des objets natifs par couche (« item », « Projectile », « LethalTerrain ») et objets fixés aux plateformes | Objets soulevés par Contour, objets frappables par Carambole |
| Corps dans une forme de capacité (Dash, Roll, Rock, Drill, Meteor…) : détection par `isInAbility` et contrôleur éteint, position et vitesse de la forme (`GetActivePlayerCollision`, sinon objet de capacité actif), invulnérabilité éventuelle | Les cinq pouvoirs. Le pont liste ces corps, décrits par leur forme et jamais posés, tant que la forme existe : Contour ne les projette pas, la bille est suspendue et ne les percute pas, Soleil et Fatum les jugent à la position de leur forme, Verre les juge quand ils se posent à la sortie de la forme. Si la détection échoue, ils disparaissent un moment de la liste : Fatum ne les frappe pas s'ils sont absents au glas, Soleil ne les juge pas pendant l'absence puis les prend à leur retour s'ils se sont écartés de leur cercle, une Carambole s'arrête (et son cooldown démarre), et Verre ne les juge pas au tick de leur retour. |
| Résurrection : même corps ou nouveau corps | Fatum (une cible ressuscitée avant le glas reste marquée si c'est le même corps), Soleil (ancien cercle ou nouveau cercle) |
| `GameTime.IsTimeStopped` et le comportement de `CooldownStoppedDuringTimeStop` (laissé à faux) | Gel des effets, écoulement des cooldowns pendant Time stop |
| Présence effective des pouvoirs dans Random, les capacités lâchées et les clones | Disponibilité en partie |

### 6.3 Simplifications assumées

- **La prédiction de Fatum** ne modélise ni la décroissance native du recul, ni le contrôle en l'air, ni les poussées
  et attractions. Le fantôme est la promesse affichée de la règle : il peut s'écarter de ce que le moteur ferait
  réellement, mais il est le même pour tous et visible de tous.
- **Verre** juge la vitesse propre du slime, pas sa vitesse relative à la plateforme. Une plateforme qui rebondit
  contre un slime ne le brise pas.
- **Carambole** ne résout que les chocs avec la bille (pas de réaction en chaîne entre les corps frappés), ne frappe
  que les objets « item », et utilise une restitution de 1,1, qui ajoute un peu d'énergie à chaque choc.
- **Contour** traite tous les objets libres lents de la même façon : il n'y a pas de règle particulière pour les
  mines, les Tesla ou les flèches.
- **Plafonds** : 16 corps marqués par Fatum, 32 corps surveillés par Soleil ou suivis par une vitre. C'est largement
  au-delà de 4 joueurs et de leurs clones, mais au-delà, les corps suivants sont ignorés.

### 6.4 Questions de design ouvertes, à trancher après les premiers tests

- **Soleil !, la taxe de tempo.** Une pause globale de 2,7 s toutes les 15 s au plus, par porteur. Le jury craignait
  un jeu en stop-and-go. Il faudra observer la fréquence réelle quand plusieurs joueurs le portent.
- **Soleil !, les morts en l'air et les projectiles préchargés.** Un corps en l'air à l'ouverture est presque
  condamné, et un projectile lancé juste avant le regard est inesquivable. C'est la règle telle qu'implémentée. Il
  faudra vérifier en jeu que le décompte de 1,5 s laisse vraiment le temps de se poser.
- **Soleil !, le crédit des poussées.** Une mort provoquée par la poussée d'un autre joueur pendant le regard est
  créditée au lanceur de Soleil, pas à l'auteur de la poussée.
- **Fatum seul.** Contre un joueur attentif, c'est un « bouge ! » : sa valeur dépend des combos. C'est assumé, mais à
  surveiller en 1v1.
- **Verre, le seuil invisible.** Les retours (« tink », fissure, traînée d'alerte) doivent suffire à faire
  comprendre la règle. Si les reculs natifs n'atteignent jamais ≈ 30 u/s (sur un dessus) ni ≈ 35 u/s (contre un mur
  ou un plafond), le pouvoir sera inerte (levier : § 5.5).
- **Carambole, la rareté des contacts.** Les bopls se croisent souvent sans se toucher, et les combats se jouent
  beaucoup à distance. La largeur de contact (`ContactSlack`, 0,15 u) et le seuil de 3 u/s sont à valider en jeu.
- **Invisibility.** Les indices de Bopl² (fantôme et tracé de Fatum, cercle de Soleil, vernis de Carambole, traînée
  d'alerte de Verre) sont dessinés à la vraie position des corps et révèlent un slime invisible. Il faut décider si
  c'est la lisibilité qui prime, ou s'il faut masquer ces indices.
- **Contour non létal.** Son intérêt dépend des arènes (proximité de l'eau et des zones mortelles). Sa puissance sur
  les grandes plateformes centrales est à observer.

Liste de contrôle technique à dérouler en jeu : voir [TECHNICAL.md](TECHNICAL.md), § 9.
