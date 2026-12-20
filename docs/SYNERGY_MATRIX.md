# Bopl² — Matrice de synergies

Ce document décrit comment les cinq pouvoirs de Bopl² (**Contour**, **Fatum**, **Soleil !**, **Carambole**, **Verre**)
interagissent entre eux et avec les capacités natives de Bopl Battle. Il est écrit à partir du code réel :
`src/Bopl2.Simulation/Powers/*.cs`, `Core/PowerWorld.cs`, `Core/SurfaceAnchor.cs`, `Core/Tuning.cs` (toutes les
constantes), ainsi que le pont `src/Bopl2/Bridge/*.cs` (ce que la simulation voit vraiment du jeu). Les règles de
chaque pouvoir sont décrites dans le [game design](GAME_DESIGN.md). Les capacités natives sont celles de
l'[analyse native](design/01_native_analysis.md), et les signes visuels ceux de la
[direction artistique](design/02_art_and_audio.md).

**Conventions.**
- Unités : unités du monde (u) et secondes. Un slime fait environ 1,5 u de large (rayon ≈ 0,76 u).
- Les durées de vol et les distances *calculées* (pas les constantes) utilisent le modèle de gravité du faux jeu
  des tests : gravité native par *tick* puis traînée verticale (`PlayerPhysics.AddGravityFactor`), réglages par
  défaut (gravité 1,6 u/s par tick, `gravity_maxFallSpeed` = 27), à 50 ticks/s. Ce sont des **ordres de
  grandeur**.
- **†** signale une interaction qui dépend d'un comportement natif **non vérifié en jeu**. Aucun test n'a pu être
  lancé dans Bopl Battle (voir [TECHNICAL.md](TECHNICAL.md), §9). Ces cas sont regroupés en fin de document (§6).
- Toutes ces interactions sont calculées dans la simulation déterministe : elles se produisent à l'identique chez
  tous les pairs d'une partie en ligne.

---

## 0. Lecture rapide

### 0.1 Étiquettes

| Étiquette | Sens |
|---|---|
| **Combo** | Les deux effets s'additionnent au profit de celui qui les enchaîne (ou de son équipe). |
| **Contre** | L'un désamorce l'autre. Le sens est précisé dans la case. |
| **Neutre** | Pas d'interaction de règle notable. |
| **Attention** | Interaction forte : elle peut frustrer, se retourner contre son auteur ou reposer sur un comportement natif non vérifié. La mitigation est décrite. |

Une case peut porter deux étiquettes (« Combo · Contre ») quand le résultat dépend de l'ordre des actions.

### 0.2 Les cinq règles, vues sous l'angle des interactions

| Pouvoir | Létal ? | Corps concernés | Le lanceur ? | Pendant Time stop | Si le lanceur meurt | Fin de l'effet |
|---|---|---|---|---|---|---|
| **Contour** | non (projette) | Fronts : corps **au sol** sur la plateforme frappée, alliés compris, **sauf** les corps du lanceur (lui et ses clones). Crête : tous les corps au sol à ±1,75 u de l'antipode. Objets libres lents (≤ 6 u/s) à ≤ 1,4 u d'un front, toutes classes. | épargné par ses fronts, lancé par sa crête | figé | l'onde continue | crête, ou plateforme disparue |
| **Fatum** | oui | Ennemis (autre joueur **et** autre équipe) à ≤ 10,5 u du lanceur au moment du lancer, clones ennemis compris, 16 au plus. Jamais d'objets. | non | compte figé | la marque continue | au glas (1,2 s de compte effectif) |
| **Soleil !** | oui | Tous les corps de slime (32 au plus), lanceur, alliés et clones compris. Un corps invulnérable ne peut pas être pris. | oui | décompte et regard figés | l'Œil continue | 1,5 s de décompte + 1,2 s de regard |
| **Carambole** | non | Tout autre corps de slime, alliés et propres clones compris, sauf un corps dans une forme de capacité (Dash, Roll…), et les objets de classe *Item*. Jamais les projectiles ni les dangers. | c'est la bille (suspendue tant qu'elle est elle-même dans une forme) | aucun choc, durée figée | le statut se termine et le cooldown démarre | 4 s, 3 chocs, second appui, ou mort |
| **Verre** | oui | Tout corps qui se colle à la vitre en arrivant d'ailleurs. | oui | aucun jugement, durée figée | la vitre reste | 6 s, nouveau lancer, ou plateforme disparue |

### 0.3 Les mécanismes partagés

Les interactions de Bopl² viennent presque toutes de sept mécanismes communs.

1. **Un seul chemin de mort.** Fatum, Soleil et Verre tuent par `PowerWorld.Kill` → `GameBridge.Kill` →
   `PlayerCollision.killPlayer` natif. L'invulnérabilité, la résurrection et le score sont donc gérés par le jeu
   lui-même †. Un corps ne peut être tué qu'**une fois par tick** (`killedThisTick`). Les effets avancent dans
   leur ordre de création, si bien que c'est le plus ancien qui obtient le crédit. Le crédit va au propriétaire de
   l'effet, y compris quand le lanceur se tue lui-même (Soleil, Verre).
2. **`PowerWorld.FateHeld`.** Tant qu'un Œil de Soleil est en phase de regard (`SoleilEye.HoldsFate`), chaque
   `FatumMark` suspend son compte à rebours. C'est la seule dépendance *explicite* entre deux pouvoirs.
3. **Ancrages de surface** (`SurfaceAnchor`). Le fantôme de Fatum (cible au sol ou atterrissage prévu) et le cercle
   de craie de Soleil (corps au sol) sont fixés au contour de la plateforme par une abscisse curviligne et une
   hauteur. Une plateforme qui rebondit, tourne ou est poussée les emporte avec elle, et une plateforme qui change de
   taille les garde à leur fraction du contour, comme les corps posés dessus : seul compte le mouvement
   **relatif au sol**. L'onde de Contour vit dans la même coordonnée, et la vitre de Verre suit le *handle* de sa
   plateforme.
4. **Instantanés.** Fatum calcule les fantômes **une seule fois, au lancer**, à partir de la vitesse et de la
   gravité propres de la cible, sans contrôle en l'air ni décroissance native des projections. Soleil trace ses
   cercles **à l'ouverture de l'Œil**, et Verre note **au lancer** qui se tient déjà sur la vitre. Tout ce qui
   change une trajectoire ensuite « réécrit » la situation.
5. **Time stop.** Quand `GameTime.IsTimeStopped()` est vrai, `PowerWorld.Step` ne fait rien. Âges, comptes,
   fronts, regards, chocs et jugements sont gelés (test `Time_stop_freezes_effects`). Lancer reste possible, et
   l'effet démarre à la reprise.
6. **La vitesse lue par le pont.** Au sol, c'est la vitesse le long de la surface plus la vitesse externe ; en
   l'air, c'est la vitesse du corps (`GameBridge.SlimeVelocity`) ; dans une forme de capacité (Dash, Roll, Rock,
   Drill, Meteor…), c'est celle de la forme (`GameBridge.TryForm`), qu'aucun pouvoir ne modifie. Le mouvement propre
   de la plateforme n'y figure pas †. Carambole (chocs) et Verre (impacts) en dépendent directement. Les pouvoirs
   écrivent les vitesses par `PowerWorld.SetSlimeVelocity` (ou `SetGroundSpeed`), qui fait relire l'instantané avant
   l'effet suivant et retient la vitesse écrite jusqu'à la fin du tick (`WrittenVelocity`) : Verre juge ainsi un
   corps projeté avec la vitesse qu'un pouvoir vient de lui donner, quel que soit l'ordre des effets.
7. **Deux fournisseurs de vitesse, trois juges.** Contour et Carambole ne tuent jamais : ils déplacent. Fatum,
   Soleil et Verre condamnent selon la position ou la vitesse. Les combos les plus forts associent donc un
   fournisseur et un juge.

**Corollaire pour Fatum.** Quand la prédiction voit la cible atterrir avant 1,2 s, le fantôme se pose au point
d'atterrissage. La cible qui atterrit garde alors le reste du compte pour s'en écarter d'un rayon (≈ 0,76 u), ce
qui ne prend qu'une fraction de seconde en marchant. Fatum tue donc surtout trois catégories de cibles : (a) celles
qui sont **encore en l'air** au glas, (b) celles qui **ne peuvent pas bouger** au moment du glas, (c) celles qu'on
**ramène** sur leur fantôme.

### 0.4 Seuils utiles

| Grandeur | Valeur | Source |
|---|---|---|
| Vitesse terminale vraie d'un slime | 25,4 u/s (27 − 1,6) | `GlassPane.TerminalFall` |
| Seuil de **bris** (Verre) | 1,18 × l'impact naturel le plus rapide contre la face, plancher 20 u/s : dessus ≈ 30 u/s (1,18 × 25,4) ; plafond ou mur ≈ 35,4 u/s (1,18 × 30, la vitesse de saut, plus grande que la course à 19 u/s) ; coins jusqu'à ≈ 46 u/s (dessus) et ≈ 50 u/s (dessous) | `GlassPane.NaturalImpact`, `GlassPane.ShatterSpeed` |
| Seuil de **fissure** (avertissement) | dessus ≈ 26,4 u/s (1,04 × 25,4) ; plafond ou mur ≈ 31,2 u/s (1,04 × 30) | `GlassPane.CrackSpeed` |
| Projection par un front de Contour | 24 u/s selon la normale + 7 u/s le long du front, soit 25 u/s | `Tuning.Contour` |
| Projection par la crête de Contour | 38 u/s selon la normale | `Tuning.Contour.CrestLaunch` |
| Objet projeté par Contour | 18 + 5 u/s (≈ 18,7 u/s) | `Tuning.Contour` |
| Délai avant la crête | (P/2 − 1,2) / 24 s, avec P le périmètre de la plateforme | `ContourWave.Step` |
| Carambole, masses égales | la cible part à **1,05 ×** la vitesse normale de la bille ; la bille garde −0,05 × (léger recul) | `CueBall.Collide`, restitution 1,1 |
| Carambole, bille d'échelle 2 (masse 4) contre échelle 1 | cible 1,68 ×, bille 0,58 × | masse = échelle² |
| Carambole, bille d'échelle 0,5 contre échelle 1 | cible 0,42 ×, bille −0,68 × (elle rebondit) | masse = échelle² |
| Vitesse maximale après un choc | 45 u/s | `Tuning.Carambole.MaxOutSpeed` |
| Échapper à Fatum | centre à plus d'un rayon (≈ 0,76 u) du fantôme au glas | `StrikeRadiusScale` = 1 |
| Tolérance de Soleil | 0,75 u, quelle que soit la taille | `Tuning.Soleil.Tolerance` |
| Corps en l'air à l'ouverture de l'Œil, à l'arrêt | sort de son cercle en ≈ 7 ticks (≈ 0,14 s) | modèle du faux jeu |
| Vol après un front (sur un dessus plat) | ≈ 0,48 s, apogée ≈ 2,1 u | modèle du faux jeu |
| Vol après la crête (sur un dessus plat) | ≈ 0,70 s, apogée ≈ 4,5 u | modèle du faux jeu |

---

## 1. Matrice 5 × 5 des pouvoirs Bopl²

On lit chaque ligne comme « ce pouvoir face à celui de la colonne ». Une même paire porte la même étiquette dans les
deux sens. La diagonale correspond au même pouvoir utilisé par deux joueurs (ou deux fois). Le détail de chaque
case est en §2.

| ↓ face à → | **Contour** | **Fatum** | **Soleil !** | **Carambole** | **Verre** |
|---|---|---|---|---|---|
| **Contour** | **Neutre · Combo** — deux ondes indépendantes. Un corps déjà projeté laisse passer le second front. | **Combo · Contre** — Contour puis Fatum : cible en vol au moment de la marque. Fatum puis Contour : la projection la sauve. | **Combo · Attention** — pendant le regard, chaque corps projeté sort de son cercle et est pris. | **Combo** — un front (25 u/s) ou la crête (38 u/s) donne de l'élan gratuit à une bille. | **Combo** — seule la crête (38 u/s) peut briser ; un front (25 u/s) ne fissure même pas. |
| **Fatum** | **Combo · Contre** — le fantôme ne suit pas la cible : toute projection après la marque réécrit le destin. | **Neutre** — deux destins indépendants : deux fantômes à éviter, une seule mort par tick. | **Combo** — le regard suspend le glas (`FateHeld`) : jamais de dilemme « bouger ou mourir ». | **Contre · Combo** — un choc réécrit le destin, et le plus souvent sauve la cible. Frapper puis marquer. | **Combo** — Fatum force à bouger, le verre punit les fuites trop rapides. |
| **Soleil !** | **Combo · Attention** — l'onde devient létale. Parade : quitter la plateforme pendant le décompte. | **Combo** — l'Œil fige le compte. Marquer pendant le regard, c'est dire « bougez dès que l'Œil se ferme ». | **Contre · Attention** — un seul Œil à la fois : le second appel rate (remboursé à 1 s). Deux joueurs peuvent enchaîner les Yeux. | **Combo · Attention** — frapper juste avant l'ouverture : la cible est en l'air quand l'Œil s'ouvre. | **Neutre** — sous le regard, personne n'accélère, donc personne ne se brise. |
| **Carambole** | **Combo** — la bille transmet la vitesse de projection. Contour relance aussi les objets posés. | **Contre · Combo** — frein d'urgence pour quitter une trajectoire marquée, ou frapper puis laisser marquer. | **Combo · Attention** — la tolérance de 0,75 u laisse place à une pichenette létale. | **Combo** — billard à deux. Chaque contact n'est résolu qu'une fois, par la bille la plus ancienne. | **Combo · Attention** — la queue de billard vers la vitre. La bille percutée peut elle-même s'y briser. |
| **Verre** | **Combo** — une vitre sous un marcheur de plafond : la crête le tire vers le bas à 38 u/s. | **Combo** — les esquives boostées (Dash, projection) deviennent dangereuses près du verre. | **Neutre** — un corps projeté pendant le regard est pris avant de toucher la vitre. | **Combo · Attention** — le frein d'urgence de la bille sauve aussi d'une vitre. | **Attention** — deux vitres possibles (une par lanceur). Le verre ne connaît pas les camps. |

---

## 2. Les paires en détail

Chaque fiche décrit la **mécanique** (ce que fait réellement le code), l'**intérêt** de la paire, puis ses
**risques et la mitigation**.

### 2.1 Contour × Fatum — Combo · Contre (l'ordre décide)

**Mécanique.** Fatum fixe le fantôme au lancer (`FatePredictor.Predict`). Pour une cible au sol, le fantôme avance
le long du contour à sa vitesse au sol multipliée par 1,2 s. Pour une cible en l'air, la prédiction intègre la
gravité et la traînée natives tick par tick, puis se colle à la plateforme où le vol est censé finir ; elle s'arrête
au niveau de l'eau. Le fantôme n'est jamais recalculé. Contour, lui, écrit une nouvelle vitesse (24 + 7 u/s) à tout
corps au sol qu'un front croise.
- **Fatum puis Contour** : la cible marquée est projetée hors de son fantôme. Elle s'échappe presque toujours,
  sauf si elle retombe à moins d'un rayon de lui au moment du glas. Pour un joueur qui possède les deux pouvoirs,
  c'est un anti-combo. Pour un allié de la cible, c'est un **sauvetage** : Contour n'épargne que les corps de son
  lanceur, donc un allié peut projeter la cible hors de sa marque.
- **Contour puis Fatum** : la cible est balistique et suit exactement le modèle de la prédiction, au contrôle en
  l'air près. Mais sur un dessus plat, le vol dû à un front dure ≈ 0,48 s (≈ 0,7 s pour la crête). La cible
  atterrit sur son fantôme bien avant le glas, puis s'en éloigne en marchant (§0.3). Le combo ne mord que si la cible
  est **encore en l'air au glas**, c'est-à-dire projetée depuis un flanc (24 u/s à l'horizontale), depuis le dessous
  d'une plateforme, au-dessus du vide, ou par la crête vers le haut d'une grande hauteur. Dans ce cas, seul le
  contrôle en l'air la sauve (test `Air_control_saves_a_ballistic_target`) †.

**Intérêt.** La paire oblige à lire la géométrie (flancs, dessous, vide) et l'ordre des sorts. La règle reste
lisible : la trajectoire pointillée et le fantôme sont visibles par tous dès la marque.

**Risques et mitigation.** Aucune mort n'arrive sans avertissement : l'onde est une bosse verte à 24 u/s, et le
fantôme est affiché pendant 1,2 s. La précision du fantôme dépend de la décroissance native des projections et du
contrôle en l'air †. S'il diverge de la trajectoire réelle en jeu, il reste juste **au sens de la règle** (on est
frappé si l'on est sur le fantôme dessiné) : c'est l'arbitrage de design assumé par `FatePredictor`.

### 2.2 Contour × Soleil ! — Combo · Attention

**Mécanique.** Pendant le regard, Soleil compare chaque corps à son cercle de 0,75 u à chaque tick. Le cercle d'un
corps au sol suit sa plateforme, donc seul le mouvement relatif au sol compte. Contour, lui, écrit 24 + 7 u/s : le
corps projeté dépasse sa tolérance en un ou deux ticks (0,75 / 25 = 0,03 s) et il est **pris**. La mort est
créditée au propriétaire de l'Œil, pas au lanceur de Contour.

Le lanceur de Contour ne risque rien : lancer un pouvoir n'est pas bouger, et ses propres fronts ne le déplacent
jamais. Il ne serait projeté que s'il se trouvait dans la zone de crête, à l'antipode. Lancée à l'ouverture de
l'Œil, l'onde a 1,2 s de regard devant elle, et chaque front parcourt 28,8 u : sur une plateforme de périmètre
≤ 60 u, elle balaie tout le contour et la crête éclate avant que l'Œil se ferme.

Lancé pendant le **décompte**, Contour projette ceux qu'il croise. Un corps encore en l'air quand l'Œil s'ouvre
reçoit un cercle fixe dans le monde, en sort en ≈ 0,14 s au plus (le temps d'une chute depuis l'arrêt) et il est pris (test
`A_body_airborne_when_the_eye_opens_falls_out_of_its_circle`).

**Intérêt.** C'est le combo létal le plus net de l'ensemble : Soleil fournit la règle, Contour la violation. Il
récompense le timing : lancer Contour à l'ouverture, ou ≈ 0,5 s avant pour attraper les corps encore en l'air.

**Risques.** Pendant le regard, la cible ne peut ni sauter (bouger, c'est être pris) ni être épargnée. Une fois
l'onde partie, il n'y a plus de parade, sauf l'invulnérabilité. En équipe, les **alliés** du lanceur de Contour sont
eux aussi projetés, donc pris.

**Mitigation, dans le code actuel.**
1. Le décompte de 1,5 s (trois carillons, un œil qui s'entrouvre) laisse le temps de quitter la plateforme d'un
   joueur qui a Contour. L'onde ne touche que les corps posés sur la plateforme frappée (test
   `Slimes_on_other_platforms_are_untouched`).
2. La distance protège : à 24 u/s, un corps placé loin sur le contour n'est atteint qu'après la fermeture de l'Œil.
3. Les recharges sont longues : un seul Œil à la fois, 15 s de recharge pour Soleil et 7 s pour Contour.
4. L'Œil juge aussi les lanceurs de Soleil et de Contour, qui doivent rester figés.

Si les playtests montrent que le combo domine, les leviers sont dans `Tuning` (`Soleil.Gaze`, `Soleil.Count`,
`Contour.Speed`).

### 2.3 Contour × Carambole — Combo

**Mécanique.** Carambole ne crée aucune énergie : il redistribue la vitesse de la bille le long de la ligne des
centres. Un front **ennemi** qui projette une bille au sol lui donne 25 u/s gratuits, et la crête 38 u/s (la crête
lance tout le monde). Une bille lancée à 38 u/s qui percute un corps de même échelle l'envoie à ≈ 39,9 u/s
(plafond 45 u/s) et s'arrête net. Une bille déjà en l'air n'est pas touchée par les fronts, qui ne projettent que
les corps au sol (test `Jumping_over_the_front_dodges_it`).

Côté objets, Contour relance les objets libres lents de toute classe (18 + 5 u/s). Carambole ne percute que les
objets classés *Item* (masse 0,35). Un objet *Item* posé que Contour fait sauter devient donc une boule à frapper.
Quels objets natifs sont de la couche `item` reste à vérifier †.

**Sa propre crête.** À pied (19 u/s), on arrive toujours un peu **après** sa propre crête. Les fronts filent à
24 u/s et s'arrêtent 1,2 u avant l'antipode, alors qu'il faut entrer dans la zone de ±1,75 u autour de lui. Par
exemple, pour P = 20 u, la crête éclate à 0,37 s et le lanceur arrive à 0,43 s. Pour surfer sa propre crête, il faut
un Dash, un Teleport, ou y avoir placé un clone ou un coéquipier : la crête ne fait aucune exception. Les fronts, eux,
projettent les coéquipiers : un coéquipier ne reçoit la crête que s'il se tient à moins de ≈ 0,65 à 1,1 u de
l'antipode (selon l'alignement des ticks), alors qu'un clone du lanceur la reçoit dans toute la zone de ±1,75 u.

**Intérêt.** C'est un combo de mobilité et de sortie d'arène où l'élan vient de l'autre pouvoir. Sous Carambole,
l'onde adverse devient une ressource.

**Risques et mitigation.** Aucun des deux pouvoirs ne tue. La bille projetée risque surtout l'eau ou une vitre
(§2.10). Tout est lisible : le geyser est visible et la bille porte un reflet ivoire et trois points rouges.

### 2.4 Contour × Verre — Combo (par la crête seulement)

**Mécanique.** Verre juge l'impact au tick où le slime se colle à la vitre. La vitesse d'impact est la composante,
contre la normale, de la vitesse relevée à la fin du tick précédent, y compris la vitesse que Contour vient d'écrire
(`PowerWorld.WrittenVelocity`). Le seuil dépend de la face : ≈ 30 u/s sur un dessus (fissure ≈ 26,4 u/s),
≈ 35,4 u/s contre un plafond ou un mur (fissure ≈ 31,2 u/s). Un front projette à 25 u/s au total, dont 24 u/s selon
la normale. Ce n'est jamais assez pour briser, ni même pour fissurer : contre un plafond ou un mur, 24 u/s restent
sous 31,2 u/s, et sur un dessus le corps retombe, la traînée native ramenant toute chute vers 25,4 u/s. La crête
projette à **38 u/s selon la normale**, avec trois cas selon le côté de la plateforme :
- **crête sur un dessus**, vers le haut, contre un plafond de verre : 38 u/s dépassent le seuil de 35,4 u/s, mais
  la vitesse tombe à ≈ 34,2 u/s dès le premier tick (modèle). Seul un plafond atteint dans le tick qui suit la
  crête est brisé : ≈ 0,7 u de montée du centre, soit au plus ≈ 2,2 u libres entre le sol et le plafond. Atteint au
  tick suivant (jusqu'à ≈ 1,3 u de montée, ≈ 2,8 u libres), il ne fait que se fissurer, et au-delà il fait « tink » ;
- **crête sur un dessous** (marcheurs de plafond), vers le bas, sur un dessus de verre : la vitesse décroît vers
  25,4 u/s, mais un impact reste mortel jusqu'à ≈ 11 u de chute du centre (modèle), dès le premier tick. Une vitre
  jusqu'à une dizaine d'unités plus bas tue ;
- **crête sur un flanc**, à l'horizontale : à 38 u/s contre une paroi de verre en face (seuil ≈ 35,4 u/s), le
  modèle prédit un bris à toute distance, car sa traînée n'est que verticale. La décroissance horizontale native
  n'est pas mesurée † : il suffirait qu'elle retire ≈ 7 % de la vitesse pour que la paroi ne casse plus.

L'onde court aussi sur une plateforme **vitrifiée**. Les corps qu'elle en décolle y retombent, et c'est sans danger
puisqu'il s'agit d'une chute.

**Intérêt.** La crête est prévisible : elle éclate à l'antipode du point d'impact. Frapper le milieu du dessus d'une
plateforme envoie la crête au milieu de son dessous. Vitrifier la plateforme d'en dessous puis frapper celle d'au-
dessus transforme le marcheur de plafond à l'antipode en projectile.

**Correction d'une idée du panel.** « Contour sous un plafond de verre tue » n'est vrai qu'avec la crête et un
plafond presque au contact (≈ 0,7 u au-dessus de la tête), jamais avec les fronts. Le vrai combo est l'inverse : une
vitre **sous** le marcheur de plafond.

**Risques et mitigation.** Le lanceur n'est immunisé ni contre sa crête (rare, voir §2.3) ni contre le verre. Les
avertissements de Verre s'appliquent : traînée scintillante sur tout corps en l'air plus rapide que son seuil sur
un dessus (le plus bas), dès le tick de la projection, étoile de fissure en cas d'impact limite, et « tink » à chaque
contact sans danger.

### 2.5 Fatum × Soleil ! — Combo (règle explicite)

**Mécanique.** Pendant le regard, `SoleilEye.HoldsFate` est vrai, donc `PowerWorld.FateHeld` aussi. Chaque
`FatumMark` sort alors de son `Step` avant d'avancer `Elapsed`. Les fantômes continuent de suivre leur plateforme
pendant ce temps. Le décompte de Soleil, lui, ne suspend rien. Test : `A_Soleil_gaze_holds_the_bell_until_the_eye_closes`.

Trois conséquences :
1. **Pas de dilemme.** Sans cette règle, une cible immobile sur son fantôme pendant le regard serait condamnée dans
   tous les cas (bouger : l'Œil ; rester : le glas). Ici, son compte attend la fermeture de l'Œil.
2. **Fatum pendant le regard.** Tout le monde est immobile, donc chaque fantôme est posé sous sa cible. Le compte de
   1,2 s ne démarre qu'à la fermeture de l'Œil : « un, deux, trois, soleil… glas ». Chacun doit alors quitter son
   fantôme de plus de 0,76 u, ce qui est facile mais exige d'être attentif.
3. **Fatum pendant le décompte.** Le reste du compte se répartit de part et d'autre du regard. Une cible qui saute
   pour fuir son fantôme juste avant l'ouverture sera en l'air quand l'Œil s'ouvrira, et donc prise.

**Intérêt.** Les deux règles temporelles se composent en un **rythme** (se figer, puis fuir) au lieu de se
contredire.

**Risques et mitigation.** Le glas peut être retardé de 1,2 s. Le *presenter* le montre : l'anneau-diaphragme se fige,
vibre et se teinte d'or pendant le regard. Le risque est faible.

### 2.6 Fatum × Carambole — Contre · Combo

**Mécanique.** Le fantôme ne suit pas les changements de vitesse. Une cible au sol percutée par une bille part à au
moins 7 u/s selon la normale du sol (`Pop`) : elle quitte son fantôme. Inversement, une bille marquée qui court vers
son fantôme peut s'arrêter net en percutant un corps de même masse, ou ralentir de moitié sur un *Item* (elle en
garde ≈ 46 %). Et une cible marquée qui fonce sur une bille
immobile s'arrête, tandis que la bille s'envole (test `Being_rammed_while_still_launches_the_cue_ball`). Carambole
**sauve** donc le plus souvent.

Le combo marche dans l'autre ordre : **frapper, puis marquer**. La cible part à 1,05 × la vitesse de la bille le long
de la ligne des centres. Si elle est poussée hors d'un rebord ou au-dessus du vide, elle sera encore en l'air au
glas (§0.3), et seul son contrôle en l'air pourra la sauver †. Un tir de précision qui renvoie sur son fantôme une
cible en fuite est possible, mais difficile.

**Intérêt.** « Fatum lit l'élan, Carambole le transfère » : la paire la plus thématique de l'ensemble.

**Risques et mitigation.** Aucun : Carambole n'est jamais létal par lui-même et le fantôme reste visible.

### 2.7 Fatum × Verre — Combo

**Mécanique.** Le code ne lie pas les deux pouvoirs, mais ils se complètent. Fatum force à bouger d'au moins 0,76 u
en 1,2 s. Verre punit les arrivées à plus de ≈ 30 u/s sur un dessus, ≈ 35 u/s contre un mur ou un plafond. Quitter
son fantôme en marchant ne présente jamais de risque ; le quitter en Dash ou en se faisant projeter vers une vitre,
si. La prédiction ignore le verre : une cible en vol prévue pour atterrir **vite** sur une vitre s'y brise avant le
glas (le crédit va à Verre ; absente au glas, la cible est comptée comme disparue, sauf si elle est revenue
entre-temps sous le même corps †). Une cible qui ne fait que tomber sur la vitre ne s'y brise pas, puisqu'une
chute est sûre, et c'est Fatum qui la juge.

**Intérêt.** La pression est double : la cible doit choisir une fuite **lente**.

**Risques et mitigation.** Faibles. Une cible au sol peut toujours fuir à pied, et le voile cyan comme les fissures
signalent le danger.

### 2.8 Soleil ! × Carambole — Combo · Attention

**Mécanique.**
1. **Avant l'ouverture.** La bille frappe une cible au sol, qui décolle à au moins 7 u/s. Si la cible est encore en
   l'air quand l'Œil s'ouvre, son cercle est fixe dans le monde et elle en tombe en ≈ 0,14 s : elle est prise. La
   bille, elle, s'arrête net (−0,05 × à masses égales) et garde pied si sa vitesse résiduelle ne dépasse pas
   4 u/s (`KeepFootingSpeed`) : sa vitesse au sol est alors ramenée à ce reste, le long du sol
   (`PowerWorld.SetGroundSpeed`). Elle peut donc être immobile à l'ouverture.
2. **Pendant le regard.** Un choc exige une vitesse de rapprochement de plus de 3 u/s, donc que la bille bouge. Mais
   elle peut bouger de **0,75 u** sans être prise. Le contact se fait à r₁ + r₂ + 0,15 ≈ 1,67 u entre les centres.
   Une bille dont le centre est à moins de ≈ 2,4 u d'une cible à l'ouverture peut donc lui donner une **pichenette** :
   la cible éjectée à 7 u/s ou plus est prise, et la bille survit si elle s'arrête dans sa tolérance. Le code
   l'aide : une bille au sol qui garde pied voit sa vitesse au sol ramenée à ce que le choc lui laisse (presque rien
   à masses égales). Mais l'exécution reste délicate : si le joueur ne lâche pas la direction aussitôt, la marche
   native la relance. Tout dépend aussi de l'accélération native de la marche †.

**Intérêt.** La paire récompense le placement pendant le décompte et la maîtrise de la marge de tolérance.

**Risques.** La pichenette peut sembler injuste (« je n'ai pas bougé »). C'est pourtant la règle voulue : être poussé
n'excuse rien (test `Small_drift_is_tolerated_and_a_pushed_body_is_caught`).

**Mitigation.** Le statut de bille se voit (reflet ivoire, trois points rouges qui orbitent). Il dure 4 s et doit
être activé à l'avance. La parade est de ne pas finir le décompte à moins de ≈ 2,4 u d'une bille. Le tireur risque
sa propre vie, avec une marge de seulement 0,75 u.

### 2.9 Soleil ! × Verre — Neutre

**Mécanique.** Il n'y a pas de lien direct. Pendant le regard, chaque corps reste à 0,75 u de son cercle : personne
n'atteint le seuil d'une vitre (≈ 30 u/s au moins). Un corps soufflé pendant le regard (explosion, Gust) sort de
son cercle en quelques ticks, et l'Œil le prend avant qu'il touche le verre. La vitre continue de vieillir pendant le regard, ce
qui en consomme 1,2 s sur 6. Pendant le décompte, chacun se précipite au sol, et toute chute sur la vitre est sûre.
Lancer Verre pendant le regard est permis (viser n'est pas bouger) : la vitre est alors prête quand l'Œil se ferme.

**Intérêt.** Faible. Les deux pouvoirs punissent des comportements opposés (bouger, aller vite) sans se recouvrir,
ce qui est sain pour l'ensemble.

**Risques et mitigation.** Aucun.

### 2.10 Carambole × Verre — Combo · Attention

**Mécanique.** À masses égales, la cible part à 1,05 × la vitesse normale de la bille. Le seuil dépend de la face
touchée : pour briser un dessus de vitre (≈ 30 u/s), il faut une bille à **≈ 28,5 u/s** le long de la ligne des
centres ; pour un mur ou un plafond (≈ 35,4 u/s), à **≈ 33,7 u/s**. C'est avant toute perte due à la gravité (et à la
décroissance native †). Verre juge la cible avec la vitesse que la bille vient de lui écrire, que la vitre soit plus
ancienne ou plus récente que la bille (tests `A_point_blank_shot_into_the_glass_shatters_with_the_glass_cast_first`
et `…_with_the_shot_cast_first`). Selon la source de vitesse, cela donne :

| Source de vitesse | Vitesse de la cible | Vers un dessus (bris ≈ 30, fissure ≈ 26,4) | Vers un mur ou un plafond (bris ≈ 35,4, fissure ≈ 31,2) |
|---|---|---|---|
| Marche (19 u/s) | 19,95 u/s | sans danger | sans danger |
| Chute à vitesse terminale (25,4 u/s) | 26,7 u/s | fissure | — (la cible part vers le bas) |
| Front de Contour (25 u/s) | 26,3 u/s | sans danger, juste sous la fissure | sans danger |
| Crête de Contour (38 u/s) | 39,9 u/s | bris | bris |
| Bille d'échelle 2, en marchant | 31,9 u/s | bris | fissure |
| Dash | la bille est suspendue pendant la forme du Dash : seule compte la vitesse qui lui reste à la sortie † | — | — |

Les composantes tangentielles sont conservées : on vise avec des angles de coupe, comme au billard.

**Le revers.** Verre n'épargne personne. Une bille immobile percutée par un corps rapide s'envole avec 1,05 × sa
vitesse, éventuellement vers une vitre, y compris celle de son propre lanceur. Le **frein d'urgence** joue dans
l'autre sens : une bille en l'air qui fonce vers une vitre peut percuter un corps de même masse en chemin et ne
garder que ≈ −5 % de sa vitesse (≈ 46 % contre un *Item*, qui ne suffit pas toujours). Elle est sauvée, et c'est le
corps percuté qui continue vers le verre.

**Intérêt.** Le pouvoir au plafond de maîtrise le plus haut (angles, masses, vitesse) rencontre le piège au gain le
plus fort.

**Risques et mitigation.** Le seuil de Verre est invisible, ce que compensent trois retours. Une traînée
scintillante apparaît sur tout corps en l'air plus rapide que son seuil sur un dessus (le plus bas), dès le tick du
choc. Une étoile de fissure marque les impacts limites. Un « tink » accompagne les contacts sans danger. Carambole
ne tue jamais par lui-même : la bille doit être lancée vers la vitre.

### 2.11 Contour × Contour — Neutre · Combo

**Mécanique.** Chaque `ContourWave` est indépendante : elle a ses propres listes de corps touchés par chaque front et
par la crête, et n'épargne que les corps de **son** lanceur. Sur une même plateforme, un corps projeté par la
première onde est en l'air, donc le front de la seconde passe sous lui. Il peut être retouché plus tard s'il est
retombé avant ce front. Les deux crêtes éclatent à deux antipodes différents. Un même joueur ne superpose jamais deux
ondes : la recharge (7 s) dépasse la vie d'une onde ((P/2 − 1,2)/24 s, moins de 1,2 s pour P ≤ 60 u). Des clones
porteurs de Contour pourraient frapper chacun de leur côté †.

**Intérêt.** Deux ondes qui se croisent demandent deux sauts bien placés, et deux crêtes doublent les rampes de
lancement. Sous Carambole, l'onde adverse est un tremplin (§2.3).

**Risques et mitigation.** Faibles : aucun des deux ne tue, et chaque front est visible.

### 2.12 Fatum × Fatum — Neutre

**Mécanique.** Deux marques forment deux `FatumMark` indépendants. Une même cible peut avoir deux fantômes, calculés
à des instants différents : fuir l'un peut mener sur l'autre. Lancer son propre Fatum n'annule pas la marque reçue.
Les marques survivent à la mort de leur lanceur (aucun test de présence dans `FatumMark.Step`). Les alliés et les
propres clones ne sont jamais marqués (`AreEnemies` exige un autre joueur **et** une autre équipe). Il y a une seule
mort par tick, et le crédit va à la marque la plus ancienne.

**Intérêt.** Une double prophétie : lire deux fantômes à la fois.

**Risques et mitigation.** Faibles. Chaque fantôme ne demande qu'à s'écarter de 0,76 u, et tous sont visibles.

### 2.13 Soleil ! × Soleil ! — Contre · Attention

**Mécanique.** Si un Œil existe déjà (`AnyLive`), `SoleilLogic.Cast` rate : il émet un raté et ramène le cooldown à
1 s, sans lancer le cooldown complet (test `One_eye_at_a_time`). Le second joueur ne peut donc pas empiler son Œil.
Il peut en revanche en relancer un dès que le premier se ferme, 2,7 s après son lancer. L'Œil juge aussi son
lanceur, et les clones ratent de la même façon.

**Intérêt.** Un jeu de bluff : qui appellera le prochain « Soleil ! » ? Et le premier Œil juge aussi l'autre joueur
qui a Soleil.

**Risques.** Deux joueurs qui ont Soleil peuvent **enchaîner** les Yeux : jusqu'à deux Yeux par 15 s, soit ≈ 5,4 s
de règle sur 15 s (36 % du temps).

**Mitigation, dans le code.** Un seul Œil à la fois, 15 s de recharge, 1,5 s de décompte annoncé, et un lanceur
lui-même soumis à la règle. **Piste non implémentée**, suggérée par un juge : une limite de fréquence par manche.

### 2.14 Carambole × Carambole — Combo

**Mécanique.** Chaque `CueBall` teste les contacts du point de vue de son propre corps. Quand deux billes se
rencontrent, l'effet le plus ancien résout le choc : il dépense **une** de ses charges et écrit les deux vitesses
(`PowerWorld.SetSlimeVelocity`), ce qui fait relire l'instantané avant que l'effet suivant n'avance. Si le jeu
rapporte bien les nouvelles vitesses †, la seconde bille voit ensuite deux corps qui s'éloignent, et aucun second
choc n'est résolu. À masses égales, les composantes le long de la ligne des centres s'échangent, à 5 % près
(restitution 1,1) : de face, à vitesses égales, les deux billes rebondissent à 110 % ; contre une bille immobile, la
bille lancée s'arrête net et l'autre part à 105 %. Le verrou de 0,3 s par paire empêche les rebonds en boucle.

**Intérêt.** Un duel de billard où la vitesse et l'angle d'approche décident de qui est envoyé.

**Risques et mitigation.** Faibles : aucune des deux billes ne tue.

### 2.15 Verre × Verre — Attention

**Mécanique.** Chaque lanceur (corps + emplacement : `CasterKey`) a **une** vitre. Un nouveau lancer la déplace, et
l'ancienne redevient pierre (test `A_second_cast_moves_the_glass_and_it_reverts_on_time`). Deux joueurs peuvent
vitrifier la même plateforme : les deux vitres jugent alors le même atterrissage. La plus ancienne tue et prend le
crédit. Pour l'autre, la mort est refusée (déjà tué ce tick), et elle affiche une fissure. Aucune vitre ne
distingue les camps : chacune menace tout le monde, son lanceur compris. Un clone qui lance Verre aurait sa propre
vitre †.

**Intérêt.** Le contrôle d'arène : avec les pouvoirs de projection, l'arène devient un labyrinthe de verre.

**Risques.** Avec plusieurs joueurs qui ont Verre et beaucoup de sources de projection, toute l'arène peut devenir
létale.

**Mitigation.** Une chute est toujours sûre et seuls les impacts boostés tuent. Une vitre dure 6 s pour 9 s de
recharge, soit au plus 2/3 du temps par joueur. Fissures et « tink », voile cyan, clignotement pendant la dernière
seconde : le danger reste lisible.

---

## 3. Bopl² face aux capacités natives

Noms des capacités : ceux de l'[analyse native](design/01_native_analysis.md). Quand un nom de classe de l'API
(`lib/GameStubs`) éclaire le comportement probable, il est cité, mais une signature n'est pas une preuve de
comportement (**†**).

### 3.1 Matrice

| Capacité native | **Contour** | **Fatum** | **Soleil !** | **Carambole** | **Verre** |
|---|---|---|---|---|---|
| **Dash** | **Combo** — un des rares moyens d'atteindre à temps sa propre crête. Un Dash aérien esquive un front. | **Contre** — l'esquive idéale (plus de 0,76 u). Un joueur en Dash a son fantôme loin devant lui. | **Attention** — un Dash pendant le regard, c'est être pris. Pendant le décompte, il sert à se mettre à l'abri. | **Neutre** † — si le Dash est bien une forme de capacité pour le pont, la bille est suspendue pendant le Dash et un corps en Dash n'est pas percuté : seule compte la vitesse gardée à la sortie †. | **Attention** — un Dash qui finit sur une vitre est jugé avec la vitesse de sa forme : au-delà de ≈ 30 u/s sur un dessus (≈ 35 u/s contre un mur), le slime se brise, lanceur compris † (test `A_dash_that_ends_on_the_glass_shatters`). |
| **Engine** | **Neutre** — l'onde suit une plateforme propulsée. | **Neutre** — un fantôme au sol suit la plateforme. Une poussée non modélisée dévie un vol †. | **Neutre** — les cercles suivent la plateforme. Un slime décroché par l'accélération est pris †. | **Neutre** — la vitesse de la plateforme n'est pas lue : pas de choc gratuit †. | **Neutre** — l'impact est jugé sur la vitesse propre du slime, pas relative à la vitre. |
| **Roll** | **Neutre** — un corps dans une forme de capacité n'est jamais « au sol » pour le pont : les fronts ne le projettent pas †. | **Contre** — un changement de cap suffit. | **Attention** — rouler pendant le regard, c'est être pris. | **Neutre** † — une boule qui roule (forme de capacité) n'est pas percutée, et une bille qui roule est suspendue jusqu'à la fin de la forme. | **Attention** — rouler le long de la vitre est sûr (tangentiel) ; y arriver vite ne l'est pas †. |
| **Grappling hook** | **Contre** — suspendu, on n'est pas au sol : les fronts passent dessous. | **Contre** — la corde n'est pas modélisée : le balancement fait sortir du fantôme. | **Attention** — suspendu, le cercle est fixe dans le monde. Se balancer ou se hisser, c'est être pris. | **Combo** — l'élan d'un balancement se transmet. | **Attention** — se balancer vers une vitre au-delà de son seuil (≈ 30 u/s sur un dessus, ≈ 35 u/s contre un mur ou un plafond), c'est se briser. |
| **Blink-teleport** | **Contre** — si la plateforme frappée disparaît, l'onde s'arrête †. | **Contre** — se téléporter hors du fantôme, c'est s'échapper ; dessus, c'est mourir. | **Attention** — tout déplacement instantané est une prise. Une plateforme qui disparaît fait tomber ses occupants. | **Neutre** — un saut de position n'est pas une vitesse : pas de choc. | **Contre** — faire disparaître la plateforme vitrifiée supprime le piège †. |
| **Teleport** | **Neutre** — un corps qui apparaît devant un front sera projeté. | **Combo · Contre** — une fuite parfaite, ou un moyen de ramener des corps voisins sur leur fantôme †. | **Attention** — tous les corps déplacés par le Teleport sont pris, son utilisateur compris. | **Neutre** — aucune vitesse n'est transmise. | **Neutre** — l'arrivée est jugée avec la vitesse du tick précédent, souvent faible. |
| **Bow** (flèches) | **Neutre** — les flèches rapides sont ignorées, et les flèches plantées sont sans doute exclues †. | **Combo** — le fantôme montre où viser dans 1,2 s. | **Attention** — tirer est permis, et pendant 1,2 s les cibles ne peuvent pas esquiver. | **Neutre** — projectiles ignorés : une flèche tue toujours la bille. | **Neutre** — aucune règle propre aux flèches (elles ne se brisent pas sur le verre). |
| **Grenade** | **Combo** — une grenade posée près d'un front est relancée à 18 + 5 u/s †. | **Combo** — le souffle rend la cible balistique avant la marque (vol long requis). | **Attention** — lancer est permis, et le souffle sort tout le monde de son cercle. | **Neutre** — choc seulement si la grenade est classée *Item* †. Un souffle peut lancer la bille. | **Combo** — le combo de base : souffler l'ennemi contre la vitre. |
| **Missile** | **Neutre** — trop rapide pour être relancé (plus de 6 u/s). | **Combo** — le pilote vise le fantôme. | **Attention** — piloter sans bouger est permis †, face à des cibles figées. | **Neutre** — projectile ignoré. | **Combo** — l'explosion projette contre la vitre †. |
| **Mine** | **Combo** — une mine libre et lente près d'un front est relancée †. | **Combo** — miner le côté vers lequel la cible doit fuir. | **Attention** — une mine qui poursuit ou explose pendant le regard tue par le déplacement qu'elle cause †. | **Attention** — si les mines sont classées *Item*, la bille les percute †. | **Combo** — l'explosion projette contre la vitre. |
| **Smoke** | **Neutre** — un nuage libre et lent pourrait être projeté †. | **Neutre** — la règle ne dépend pas de la vue. Fantômes dessinés par-dessus ? †. | **Neutre** — l'Œil voit à travers (règle purement positionnelle). | **Neutre** | **Neutre** — le voile cyan peut être masqué †. |
| **Meteor** | **Neutre** — deux projections indépendantes. | **Neutre** — fantôme au point d'impact : il suffit de s'en écarter après l'atterrissage, sauf temps de récupération natif †. | **Attention** — plonger, c'est être pris, et l'onde de choc sort les voisins de leur cercle. | **Neutre** † — en piqué (forme de capacité), la bille est suspendue et ne frappe rien ; elle reprend à la sortie. | **Attention** — un piqué qui finit sur une vitre est jugé avec la vitesse de sa forme et brise presque sûrement le plongeur †, et l'onde de choc projette les voisins. |
| **Spike** | **Neutre** — la pointe est fixée à la plateforme, donc exclue †. | **Combo** — un piège sur l'issue de la cible. | **Attention** — la poussée de la pointe déplace ses victimes, et peut-être le lanceur (`selfPushMultiplier`) †. | **Neutre** — la poussée apporte de la vitesse à transmettre. | **Combo** — la poussée (`knockAwayStr`) envoie contre la vitre †. |
| **Tesla coil** | **Neutre** — les bobines plantées sont sans doute exclues †. | **Combo** — l'arc ferme une issue. | **Neutre** — rester immobile ne protège pas d'un arc natif. | **Combo** — envoyer un corps dans un arc. | **Neutre** |
| **Black hole** | **Attention** — un trou noir lent près d'un front pourrait être relancé †. S'il avale la plateforme, l'onde s'arrête †. | **Attention** — l'attraction n'est pas modélisée : le fantôme est approximatif. | **Attention** — l'attraction sort les corps de leur cercle. | **Combo · Contre** — dégager un allié de l'attraction ou y envoyer un ennemi. Le trou (*Hazard*) n'est jamais percuté. | **Contre** — avaler la plateforme vitrifiée met fin à la vitre †. |
| **Platform** | **Combo** — une plateforme créée est une surface valide, et un petit périmètre donne une crête rapide. | **Contre** — créer un sol pour atterrir plus tôt : la prédiction ignore les plateformes créées après la marque. | **Neutre** — créer une plateforme est permis, et les cercles s'y attachent. | **Neutre** | **Combo** — vitrifier la plateforme qu'on vient de créer (portée 14 u), ou s'abriter derrière. |
| **Rock** | **Neutre** — une pierre est une forme de capacité, jamais « au sol » : les fronts ne la projettent pas †. | **Neutre** — une chute de pierre est balistique, donc le fantôme est fiable † ; elle est jugée à la position de sa forme. | **Neutre** — une pierre immobile reste dans son cercle (jugée à la position de sa forme) †. | **Neutre** † — une pierre n'est pas percutée, et une bille changée en pierre est suspendue. | **Attention** — une pierre n'est jugée qu'en se collant à la vitre à la sortie de sa forme, avec la dernière vitesse de la forme : trop rapide, elle se brise †. |
| **Drill** | **Neutre** — dans la forme du Drill, on n'est jamais « au sol » †. | **Contre** — la trajectoire souterraine n'est pas modélisée. | **Attention** — forer, c'est bouger, donc être pris. | **Neutre** † — forme de capacité : ni percutée, ni bille active. | **Attention** — la gravité propre du Drill (`strongGravity`) peut dépasser le seuil †. |
| **Invisibility** | **Attention** — l'étoile d'écume trahit la position du corps projeté. | **Attention** — le fantôme et les pointillés partent du corps invisible. | **Attention** — un cercle de craie est dessiné sous chaque corps, invisible compris. | **Attention** — l'anneau ivoire et les points rouges entourent la bille invisible. | **Attention** — les traînées d'avertissement trahissent un corps rapide invisible. |
| **Growth/Shrink ray** | **Neutre** — les vitesses de projection sont fixes. Une plateforme redimensionnée change de périmètre, relu à chaque tick. | **Attention** — la portée du glas vaut le rayon actuel : plus on grandit, plus il est dur à fuir †. | **Attention** — grandir au sol soulève le centre ; au-delà de 0,75 u, on est pris †. | **Combo** — masse = échelle² : une bille d'échelle 2 envoie la cible à 1,68 ×. | **Neutre** — le seuil dépend de la gravité, de la course et du saut du slime, pas de sa taille †. |
| **Duplicator** | **Combo** — ses propres clones échappent à ses fronts, mais pas à sa crête. | **Attention** — chaque clone ennemi est marqué (16 cibles au plus). | **Attention** — chaque clone est surveillé, et un clone créé pendant le regard reçoit son cercle. | **Combo** — tous les clones sont percutables, les siens compris. Pendule de Newton seulement si les clones sont eux-mêmes des billes †. | **Attention** — chaque clone peut se briser, et un clone qui lance Verre a sa propre vitre †. |
| **Gust**, **Push** | **Neutre** — l'onde suit la plateforme poussée. | **Combo** — repousser la cible sur son fantôme au glas. | **Attention** — pendant le regard, c'est un cône létal, et l'utilisateur reste immobile. | **Combo · Contre** — lancer une bille dans la foule, ou s'en servir comme frein d'urgence contre une sortie d'arène. | **Combo** — pousser contre la vitre. |
| **Macho throw** | **Neutre** | **Combo** — rattraper la cible et la relancer sur son fantôme. | **Attention** — saisir quelqu'un le déplace : il est pris. | **Combo** — jeter quelqu'un sur une bille : c'est la bille qui devient le projectile. | **Combo** — lancer contre la vitre (`throwSpeed` non mesuré) †. |
| **Magnet gun** | **Neutre** | **Combo** — attirer la cible sur son fantôme. | **Attention** — attirer, c'est déplacer, donc faire prendre. | **Neutre** | **Combo** — projeter objets et slimes contre la vitre †. |
| **Beam** | **Contre** — un front peut déloger un tireur au sol †. | **Combo** — viser le fantôme. | **Attention** — tirer est permis, mais `onExitUpSpeed` suggère une poussée en fin de tir †. | **Neutre** | **Neutre** — le rayon ne se réfléchit pas sur le verre. |
| **Time stop** | **Neutre** — l'onde se fige, puis reprend. | **Contre** — le compte est figé, et celui qui arrête le temps peut quitter son fantôme. | **Attention** — celui qui arrête le temps et bouge pendant l'arrêt est pris à la reprise. | **Neutre** — aucun choc pendant l'arrêt, donc pas de « casse » différée. | **Attention** — un atterrissage pendant l'arrêt est jugé à la reprise, avec la vitesse d'avant l'arrêt. |
| **Revive** | **Neutre** — l'indicateur de résurrection (un `BoplBody`) pourrait être projeté †. | **Contre** — mort avant le glas, la cible n'est plus frappée. Ressuscitée avant le glas sous le même corps, elle reste marquée et elle est jugée là où elle réapparaît : ailleurs, elle s'échappe †. | **Attention** — un nouveau corps reçoit un cercle à son apparition, un corps ressuscité sous le même corps retrouve son ancien cercle. Non protégé, il est pris s'il tombe ou réapparaît hors de son cercle †. | **Neutre** — le statut de bille finit avec le corps et son cooldown démarre : le corps ressuscité revient sans bille. | **Neutre** — la mort par bris passe par le chemin natif, donc la résurrection s'applique. |
| **Random** | **Neutre** — peut tirer Contour au sort (liste maîtresse partagée) †. | **Neutre** — idem. | **Neutre** — idem. | **Neutre** — idem. | **Neutre** — idem. |

### 3.2 Les interactions natives importantes, en détail

#### Time stop

**Mécanique.** Pendant l'arrêt, `PowerWorld.Step` ne fait rien. Bopl² ne tue, ne projette et ne juge donc **rien**
tant que le temps est arrêté, et chaque effet reprend exactement là où il en était (test `Time_stop_freezes_effects`).
Celui qui a arrêté le temps continue de bouger (comportement natif †). Les cooldowns des pouvoirs Bopl² ne
s'arrêtent pas (`PowerAbility.CooldownStoppedDuringTimeStop` = faux) †.
- **Contour** : le front reste où il est. Un corps arrivé sur la plateforme pendant l'arrêt sera projeté si le
  front passe sur lui après la reprise.
- **Fatum** : le compte est figé. Celui qui arrête le temps peut quitter tranquillement son fantôme. Les cibles
  figées reprennent leur élan ensuite, et leur fantôme reste valable si l'arrêt natif conserve les vitesses †. Un
  Fatum lancé pendant l'arrêt prédit à partir des vitesses lues pendant l'arrêt †.
- **Soleil !** : décompte et regard sont figés. À la reprise, `Watch` compare chaque corps à son cercle : celui qui
  arrête le temps et s'est déplacé de plus de 0,75 u est **pris dès le premier tick**. L'Œil se souvient. Les corps
  figés n'ont pas bougé et ne risquent rien. Un Soleil lancé pendant l'arrêt ne commence son décompte qu'à la
  reprise : le premier carillon sonne au lancer, les deux suivants 0,5 s et 1 s après la reprise, et l'Œil s'ouvre
  1,5 s après la reprise. Le télégraphe est intact.
- **Carambole** : l'âge du statut et les chocs sont gelés. La « casse différée » imaginée par le concept (heurter
  des corps figés qui partent tous à la reprise) **n'est pas implémentée**. À la reprise, le test balayé utilise
  les vitesses du premier tick : une bille collée à un corps figé et qui avance vers lui à plus de 3 u/s le
  percute à ce moment-là.
- **Verre** : la vitre ne juge rien pendant l'arrêt, et sa mémoire du « tick précédent » date d'avant l'arrêt. Un
  corps qui s'est posé sur la vitre pendant l'arrêt (en pratique, celui qui a arrêté le temps) est jugé au premier
  tick de la reprise **avec sa vitesse d'avant l'arrêt**. Cette vitesse est en général quasi nulle chez un joueur qui
  chargeait son Time stop : son atterrissage est alors sans danger quelle que soit sa vitesse réelle pendant
  l'arrêt.

**Intérêt.** Le Time stop ne permet pas de tromper l'Œil, mais il offre une fuite gratuite face à Fatum. Les deux
réponses sont lisibles, puisqu'elles suivent l'idée que « le monde de Bopl² est gelé lui aussi ».

**Risques et mitigation.** Le cas de Verre est une incohérence mineure : un atterrissage « gratuit » pour celui qui
arrête le temps, à vérifier en jeu. Il n'y a pas de mort cachée : tout jugement arrive après la reprise, à la vue de
tous.

#### Revive

**Mécanique.** Les morts de Bopl² passent par `killPlayer` natif, donc la résurrection native s'applique (cf.
TECHNICAL §5) †. Deux lectures restent possibles. L'API (`ReviveEffect.emptyPlayerPrefab` est un `SlimeController`)
laisse penser que le jeu crée **un nouveau corps**, donc un nouveau *handle* †. Le pont prévoit aussi le cas d'un
corps éteint en attendant d'être ressuscité : il n'est pas vu tant qu'il est mort, mais les écritures de cooldown
l'atteignent encore (`BridgeView.AnySlime`) †.
- **Fatum** : seule compte la présence au glas. Une cible absente à cet instant est comptée comme disparue (état
  `Gone`, test `A_target_that_dies_first_is_forgotten`). Une cible ressuscitée avant le glas sous le même *handle*
  reste marquée et elle est jugée là où elle réapparaît. Un nouveau corps n'est pas une cible.
- **Soleil !** : un corps qui apparaît pendant le regard reçoit un cercle là où il apparaît (test
  `A_body_that_appears_during_the_gaze_gets_its_own_circle`). S'il est protégé (invulnérable), son cercle le suit
  jusqu'à la fin de la protection (test `A_protected_body_cannot_be_caught_while_protected`). S'il apparaît **en
  l'air et sans protection**, il tombe de son cercle en ≈ 0,14 s et il est repris, ce qui fait une double mort
  possible. Tout dépend de la protection native à la résurrection †. Si le corps garde le même *handle* et avait été
  pris, il est ignoré jusqu'à la fin du regard. S'il était mort d'autre chose, il retrouve son ancien cercle : il est
  pris s'il réapparaît à plus de 0,75 u de celui-ci, sauf s'il est protégé.
- **Carambole** : le statut finit avec le corps (`Cancelled`) et son cooldown démarre aussitôt (test
  `A_body_missing_from_the_round_for_a_while_cannot_rearm_for_free`) : le corps ressuscité revient avec
  l'emplacement en recharge, jamais avec une bille gratuite.
- **Effets posthumes** : la marque de Fatum, l'Œil, l'onde et la vitre survivent à la mort de leur lanceur (aucun
  de ces effets ne teste sa présence). Un lanceur peut donc tuer après sa propre mort.
- L'indicateur de résurrection (`RevivePositionIndicator`) porte un `BoplBody`. S'il se trouve sur une couche que
  lit le pont (`item`, `Projectile`, `LethalTerrain`) et n'est pas attaché à une plateforme, Contour pourrait le
  projeter et Carambole le percuter (s'il est classé *Item*) †.

#### Duplicator (clones)

**Mécanique.** Un clone est un `SlimeController` qui porte le `PlayerId` de son joueur. Il est énuméré comme les
joueurs, dans l'ordre déterministe de `Updater.updatables`. L'API expose `SpawnClone` et `SpawnAbilityLessClone` :
selon le cas, un clone porte ou non des capacités, et pourrait donc lancer des pouvoirs Bopl² †.
- **Contour** : les fronts épargnent **tous** les corps du joueur lanceur, clones compris (`s.PlayerId == OwnerId`).
  La crête lance tout le monde, et les clones ennemis sont projetés.
- **Fatum** : tous les corps ennemis dans le rayon sont marqués, clones compris, jusqu'à 16 (`MaxTargets`). Au-delà,
  les corps en trop ne le sont pas. Chacun a son propre fantôme. Si les clones partagent une même entrée †, les
  sauver tous devient un casse-tête.
- **Soleil !** : chaque corps est surveillé, jusqu'à 32. Un clone créé pendant le regard reçoit son cercle à sa
  création : s'il apparaît posé et immobile, il ne risque rien ; s'il apparaît en l'air, il est pris.
- **Carambole** : la bille percute tout corps autre qu'elle-même, ses propres clones compris. Mais seuls les contacts
  **de la bille** sont résolus : un clone percuté ne transmet rien au suivant. Le « pendule de Newton » du concept ne
  fonctionne que si chaque clone est lui-même une bille †.
- **Verre** : chaque clone peut se briser. La vitre est attachée à la clé de lanceur (corps + emplacement), si bien
  qu'un clone qui lance Verre a sa propre vitre †. Les effets lancés par un clone continuent après sa disparition,
  sauf Carambole.
- **Plateformes dupliquées** (`DuplicatePlatformEffect` †) : la copie est une nouvelle plateforme, et les ancrages
  existants restent sur l'original.

**Risques et mitigation.** Avec beaucoup de clones, les plafonds (16 pour Fatum, 32 pour Soleil et Verre) laissent
des corps hors règle. Le résultat reste déterministe, et le cas est extrême.

#### Invisibility

**Mécanique.** L'invisibilité native atténue le sprite du joueur (`Invisibility.SetAlphaBasedOnPlayerInvisibiltyTime`)
†. Le corps reste dans les listes du jeu : la simulation le voit et applique les règles normalement, ce qui est
correct pour le déterminisme, puisque la visibilité n'entre dans aucune décision. Les *presenters*, en revanche,
dessinent les indices **à la position du corps** sans tenir compte de l'invisibilité :
- **Fatum** : la ligne pointillée part du corps de la cible, et le fantôme montre sa position **future** ;
- **Soleil !** : un cercle de craie sous chaque corps, et un iris qui suit le corps le plus proche de sortir ;
- **Carambole** : l'anneau ivoire et les points rouges autour de la bille ;
- **Verre** : les traînées d'avertissement des corps rapides ;
- **Contour** : l'étoile d'écume au point de projection.

**Risque.** Bopl² trahit partiellement un joueur invisible, et Fatum révèle même où il **sera**. C'est la seule
interaction de cette liste qui affaiblit nettement une capacité native.

**Mitigation.** Il n'y en a **aucune dans le code actuel**. Piste, côté présentation uniquement (sans effet sur la
simulation) : atténuer les indices **attachés au corps** (pointillés, anneau de bille, traînées) pour les joueurs
invisibles, en lisant le même minuteur que le jeu. Le fantôme et le cercle de craie sont des indices de règle que la
direction artistique interdit d'atténuer (§1 de [02_art_and_audio](design/02_art_and_audio.md)) : c'est un
arbitrage à trancher.

#### Capacités qui bougent, créent ou suppriment des plateformes

**Les sources.** Les plateformes de Bopl sont élastiques et mobiles. Les flèches les poussent (analyse native, §1.2).
L'onde de choc de Gust a une `platformForce`, la corde du Grappling hook une `platformPullStr`, et celle de Meteor
une `groundForce` †. Pour Engine, l'API (`RocketEngine.srr`, `LocalPlatformPosition`) indique un moteur **fixé à une
plateforme**, alors que l'analyse native le range en mobilité (« jetpack ») : c'est à vérifier †. Platform crée des
plateformes (`PlatformTransform.platformPrefab`, un `StickyRoundedRectangle`). Le Duplicator peut en copier, et le Growth/Shrink ray
probablement en redimensionner (`ResizablePlatform`) †. Le *Blink gun* (`ShootQuantum`, `WallDuration`) en fait
disparaître temporairement, et un trou noir peut en avaler (commentaire de `ContourWave.Step`) †.

**Par pouvoir :**
- **Contour** : l'onde vit en abscisse curviligne et suit donc les rebonds, les poussées et les rotations. Le
  périmètre est relu à chaque tick et le point d'impact garde sa fraction du contour, ce qui couvre aussi un
  redimensionnement. Si la plateforme n'existe plus pour
  le pont, l'onde se termine (test `Ripple_ends_when_its_platform_disappears`). Une plateforme *cachée* sans être
  détruite pourrait rester « vivante » pour le pont, qui ne teste que `IsDestroyed` † : l'onde courrait alors sur un
  contour vide, sans projeter personne.
- **Fatum** : le fantôme d'une cible au sol est collé à sa plateforme (test `The_ghost_of_a_grounded_target_rides_its_platform`).
  Être emporté par sa plateforme ne sauve donc pas : il faut bouger par rapport au sol. La prédiction en vol
  lance ses rayons contre les plateformes **au moment du lancer** : une plateforme qui se déplace ensuite dans la
  trajectoire change l'atterrissage réel, pas le fantôme.
- **Soleil !** : les cercles des corps au sol suivent leur plateforme (test `Circles_ride_their_platform`). Une
  plateforme poussée ou qui rebondit ne tue pas ses passagers, **tant qu'ils restent au sol**. Une poussée assez
  violente pour décrocher le slime (décrochage natif †) le fait tomber de son cercle : il est pris. Une plateforme
  qui disparaît fait tomber ses occupants (un ancrage dont la plateforme a disparu reste à sa dernière position) :
  ils sont pris.
- **Carambole** : la vitesse lue au sol n'inclut pas le mouvement de la plateforme †. Deux corps rapprochés par
  leurs seules plateformes ne se « percutent » pas, et une plateforme projetée contre une bille ne déclenche aucun
  choc.
- **Verre** : la vitre suit sa plateforme. L'impact se mesure sur la vitesse **propre** du slime : une plateforme de
  verre projetée contre un slime ne le brise pas. Le « piège du recul » du concept (vitesse relative) **n'est pas
  implémenté**. Toute plateforme que touche le rayon peut être vitrifiée, y compris une plateforme créée (le pont
  parle de « toute plaque arrondie » †). La vitre disparaît avec sa plateforme (test `The_glass_goes_when_its_platform_goes`).

**Intérêt et mitigation.** L'ancrage de surface est la décision clé : seul le mouvement **relatif** compte. Les
plateformes qui bougent ne créent donc pas de morts injustes, et les ondes, fantômes et cercles restent cohérents
sur des îles élastiques ou en rotation.

#### Growth/Shrink ray

**Mécanique.** L'API (`ShootScaleChange` → `ScaleChanger`, avec `PlayerMultiplier`, `multiplier`,
`blackHoleGrowthInverse01`) indique un changement d'échelle des joueurs, des objets et des trous noirs †. Le pont lit
l'échelle **du joueur** (`Player.Scale`), qui donne la masse dans Carambole, et le **rayon du corps**
(`playerPhysics.radius`), qui sert aux contacts et à la portée du glas. Que le rayon change avec l'échelle reste à
vérifier †.
- **Carambole** : masse = échelle². Une bille d'échelle 2 (masse 4) envoie une cible d'échelle 1 à 1,68 × sa
  vitesse et garde 58 % de la sienne. En marchant (19 u/s), cela donne 31,9 u/s : de quoi briser un dessus de vitre
  (≈ 30 u/s), mais seulement fissurer un mur ou un plafond (≈ 35,4 u/s). Une bille d'échelle 0,5 rebondit (−68 %)
  et ne transmet que 42 %. Les clones ont l'échelle de leur joueur.
- **Fatum** : la portée du glas vaut le **rayon actuel**, relu à chaque tick jusqu'au glas. Grandir après la marque
  élargit le cercle de frappe, rétrécir le réduit, et la position du fantôme ne change pas †.
- **Soleil !** : la tolérance est fixe (0,75 u) quelle que soit la taille, et la hauteur du cercle est mesurée à
  l'ouverture. Grandir pendant le regard soulève le centre d'un corps posé du gain de rayon : un gain de plus de
  0,75 u (à peu près doubler un slime de 0,76 u de rayon) suffit à se faire prendre †. Rétrécir l'abaisse de moins
  de 0,75 u pour les facteurs courants.
- **Contour** : les vitesses de projection sont fixes (24, 7 et 38 u/s) quelle que soit la masse. Une plateforme
  redimensionnée change de périmètre.
- **Verre** : les seuils viennent de la gravité, de la course et du saut du slime (`PlayerPhysics`), pas de sa
  taille. Si la projection native dépend de la
  taille (les petits volant plus loin †), les petits slimes atteignent le seuil plus facilement.

#### Les projections natives (Gust, Push, Grenade, Macho throw, Meteor, Spike, Magnet gun, Missile)

Deux pouvoirs transforment toute projection native en mort. **Verre** tue si l'impact boosté dépasse le seuil de la
face, à un endroit choisi : ≈ 30 u/s sur un dessus, ≈ 35 u/s contre un mur ou un plafond. **Soleil !** tue dès que la
projection a lieu pendant le regard, à n'importe quelle vitesse. Le seuil de Verre est relatif à la physique du
slime (« plus vite que tout mouvement propre » : chute, course, saut) : il ne dépend d'aucune vitesse de projection,
mais **aucune vitesse de projection native n'a été mesurée** †. Contour et Carambole jouent le rôle inverse : ce sont
des projections non létales qui fournissent la vitesse à ces juges.

**Mitigation.** Pour Verre : chute toujours sûre, fissures, traînées d'avertissement. Pour Soleil : le décompte.

#### Les tirs pendant le regard (Bow, Beam, Missile, Grenade)

Par conception, viser, lancer, tirer ou créer une plateforme laissent le corps en place, donc restent permis
(commentaire de `SoleilLogic`). Pendant 1,2 s, les cibles ne peuvent pas esquiver sans être prises : le regard est
une fenêtre de tirs faciles pour qui a une capacité de tir. Le tireur doit lui aussi rester immobile. Certaines
capacités natives semblent déplacer leur utilisateur (`Beam.onExitUpSpeed`, `Spike.selfPushMultiplier`) et
pourraient le faire prendre †.

**Mitigation.** Le décompte de 1,5 s laisse le temps de se mettre hors des lignes de tir. Le regard est court, et
l'Œil n'existe qu'un à la fois, avec 15 s de recharge.

---

## 4. Synthèse

### 4.1 Combos intéressants (profondeur et maîtrise)

1. **Carambole → Verre, la queue de billard.** Il faut ≈ 28,5 u/s le long de la ligne des centres vers un dessus de
   vitre, ≈ 33,7 u/s vers un mur ou un plafond. Les angles de coupe orientent la cible. Une bille grossie (échelle 2)
   qui marche envoie sa cible à ≈ 31,9 u/s : de quoi briser un dessus, seulement fissurer un mur (§2.10).
2. **Crête de Contour → Verre.** Vitrifier la plateforme d'en dessous, puis frapper le dessus de celle d'au-dessus :
   le marcheur de plafond à l'antipode est tiré vers le bas à 38 u/s. Sur un flanc, la crête vise une paroi de verre
   en face (§2.4).
3. **Contour ou Carambole → Fatum, sur un vol long.** Projeter depuis un flanc, un dessous ou au-dessus du vide, pour
   que la cible soit encore en l'air au glas. Sur un dessus plat, le combo ne marche pas (§2.1, §2.6).
4. **Fatum + Bow, Beam ou Missile.** Le fantôme est une visée publique à 1,2 s : la cible doit dévier, et le tireur
   anticipe la déviation.
5. **Soleil ! + Gust, Grenade ou Contour.** Le décompte devient un jeu de placement : s'éloigner des sources de
   projection pendant 1,5 s, ou s'en approcher pour s'en servir (§2.2).
6. **Carambole + Growth ray.** La masse est au carré : une bille grosse est une boule de bowling, une petite rebondit
   (§3.2).
7. **Platform puis Verre.** Créer une plateforme et la vitrifier aussitôt (portée 14 u) donne un mur de verre là où
   on le veut.
8. **Carambole comme frein d'urgence.** Contre une sortie d'arène (Gust) ou une vitre : percuter un corps de même
   masse pour ne garder que ≈ 5 % de sa vitesse, en sens inverse (≈ 46 % contre un *Item*).
9. **Fatum + Verre.** Forcer une fuite près du verre, où seule une fuite lente reste sûre (§2.7).
10. **Soleil ! contre Time stop.** Celui qui arrête le temps peut agir pendant l'arrêt, mais l'Œil le prend s'il
    n'est pas revenu dans son cercle à la reprise.

### 4.2 Combos problématiques et leur mitigation

| Combo | Problème | Mitigation (code actuel) | Suite |
|---|---|---|---|
| **Contour (ou toute projection) pendant le regard** | Une fois l'onde partie, la cible n'a plus de parade. Les alliés du lanceur de Contour sont aussi projetés. | Décompte de 1,5 s annoncé, onde limitée à la plateforme frappée, propagation à 24 u/s (distance), 15 s de recharge et un seul Œil, lanceurs soumis à la règle. | Surveiller en playtest. Leviers dans `Tuning` (`Soleil.Gaze`, `Contour.Speed`). |
| **Tirs pendant le regard** | 1,2 s de cibles qui ne peuvent pas esquiver. | Décompte pour se mettre à couvert, tireur immobilisé lui aussi, regard court. | Mesurer en jeu le recul éventuel des capacités de tir †. |
| **Indices Bopl² et Invisibility** | Fantôme, cercle, anneau et traînées révèlent un joueur invisible, et même sa position future. | **Aucune.** | Atténuer côté présentation les indices attachés au corps (§3.2), à arbitrer. |
| **Enchaînement d'Yeux** (plusieurs joueurs qui ont Soleil) | Jusqu'à ≈ 36 % du temps sous la règle avec deux joueurs. | Un Œil à la fois, 15 s de recharge, raté remboursé à 1 s. | Limite de fréquence par manche (non implémentée). |
| **Pichenette de Carambole pendant le regard** | « Je n'ai pas bougé » : la cible est prise parce qu'on l'a poussée. | Statut très visible, activé à l'avance, et tireur qui risque sa vie (marge de 0,75 u). Règle voulue : être poussé n'excuse rien. | Vérifier en jeu que c'est lisible. |
| **Le verre ne protège pas son lanceur** | Meteor, Dash, bille percutée ou crête vers sa propre vitre : il se brise. | Voulu (« le lanceur compris ») : voile, fissures, traînées, et chute toujours sûre. | — |
| **Time stop + Verre** | Un atterrissage pendant l'arrêt est jugé avec la vitesse d'avant l'arrêt. | Incohérence mineure, presque toujours en faveur de celui qui arrête le temps. | Vérifier en jeu. Corrigible, par exemple en ne jugeant pas un corps dont l'état précédent date d'avant l'arrêt. |
| **Précision du fantôme de Fatum** | La décroissance native des projections et le contrôle en l'air ne sont pas modélisés †. | Le fantôme **est** la règle, montré à tous. Le contrôle en l'air sauve, comme prévu. | Mesurer l'écart en jeu. |
| **Croissance pendant le regard** | Un gain de rayon de plus de 0,75 u fait prendre un corps immobile †. | Aucune spécifique. | Vérifier si le rayon suit l'échelle. |
| **Clones en masse** | Au-delà de 16 (Fatum) ou 32 (Soleil, Verre) corps, les corps en trop sont hors règle. | Déterministe, cas extrême. | — |
| **Objets natifs projetés par Contour** | Trous noirs, mines, indicateurs de résurrection pourraient être relancés s'ils sont des corps libres lents †. | Seuls les objets lents (≤ 6 u/s) à 1,4 u d'un front sont touchés. Les objets attachés aux plateformes sont exclus. | Vérifier objet par objet en jeu. |
| **Corps dans une forme de capacité** (Dash, Roll, Rock, Drill, Meteor…) | Le pont les détecte (`isInAbility`, contrôleur éteint, forme vivante) et les décrit par leur forme, jamais posés : Contour ne les projette pas, la bille est suspendue et ne les percute pas, Soleil et Fatum les jugent à la position de leur forme, et Verre ne les juge qu'en se posant à la sortie de la forme. Si la détection échoue †, ils disparaissent un moment de la liste : la bille s'arrête (cooldown lancé), Fatum ne les frappe pas s'ils sont absents au glas, Soleil les prend à leur retour s'ils se sont écartés de leur cercle, et Verre ne les juge pas au tick de leur retour. | Détection par `GameBridge.IsInAbilityForm`, comme les mods publiés ; tests du faux jeu sur les formes (Carambole, Soleil, Fatum, Verre). | **Première vérification en jeu** (§6). |

### 4.3 Combos fun

1. **« Un, deux, trois… glas ! »** — Fatum lancé pendant le regard. Tout le monde se fige, puis l'Œil se ferme et
   chacun doit quitter son fantôme dans la seconde (§2.5).
2. **Surfer la crête.** Laisser l'onde adverse arriver jusqu'à soi et sauter de la crête à 38 u/s (apogée ≈ 4,5 u
   sur un dessus plat). On peut aussi placer un clone ou un coéquipier à l'antipode de sa propre onde.
3. **La double vague.** Deux joueurs qui ont Contour frappent la même île : deux paires de fronts, deux geysers.
4. **Le duel de billard.** Deux billes de face rebondissent toutes deux à 110 %. La plus rapide l'emporte.
5. **Bowling.** Une bille grossie au Growth ray dans une foule de clones : chaque choc compte, dans la limite de
   trois charges.
6. **Jongler avec les objets.** Contour fait sauter les objets posés (18 + 5 u/s), et une bille percute au vol ceux
   qui sont classés *Item* †.
7. **Le plafond de verre.** Vitrifier une dalle sous des marcheurs de plafond, puis les tirer dessus avec la crête
   d'en haut.
8. **L'anti-Meteor.** Vitrifier la plateforme sous un joueur qui prépare son piqué : son propre impact le brise †.
9. **Téléporter le destin.** Poser l'indicateur de Teleport sur un fantôme de Fatum, si le Teleport natif emporte
   bien les corps voisins (`TeleportIndicator.TeleportEveryoneLaterThisFrame`) †.
10. **L'Œil se souvient.** Arrêter le temps pendant le regard pour se repositionner, et se faire prendre à la
    reprise.

---

## 5. Ce que le panel avait prévu, et ce que le code confirme

Lors de la phase de concepts, trois juges indépendants ont noté 28 concepts sur 10 critères. Pour les cinq pouvoirs
retenus, les notes du critère « potentiel de synergie » sont les suivantes :

| Pouvoir | Juge 1 | Juge 2 | Juge 3 | Total « synergie » | Total général (10 critères) |
|---|---|---|---|---|---|
| Soleil ! | 8 | 9 | 8 | 25 | 229 |
| Fatum | 9 | 8 | 8 | 25 | 227 |
| Verre | 9 | 7 | 9 | 25 | 203 |
| Contour | 8 | 8 | 8 | 24 | 218 |
| Carambole | 8 | 8 | 7 | 23 | 216 |

Le tableau suivant confronte les combos cités par les juges dans leurs justifications au code actuel.

| Combo annoncé | Verdict du code |
|---|---|
| « Toute projection pendant le regard de Soleil est létale » (Contour, Carambole) | **Confirmé** (§2.2, §2.8). |
| « Une projection de Contour ou de Carambole rend le fantôme de Fatum presque inévitable » | **Partiel.** Vrai seulement si la cible est encore en l'air au glas. Sur un dessus plat, elle atterrit en ≈ 0,5 s et s'écarte à pied (§2.1). Le contrôle en l'air sauve (test). |
| « Contour sous un plafond de verre tue » | **Partiel.** Seulement avec la crête (38 u/s) et un plafond presque au contact (≈ 2,2 u libres au plus, atteint dès le premier tick). Les fronts (25 u/s) ne brisent jamais. Une vitre **sous** un marcheur de plafond est bien plus efficace (§2.4). |
| « Une Carambole envoie un ennemi contre une vitre, qui se brise » | **Confirmé**, sous condition de vitesse : à masses égales, ≈ 28,5 u/s vers un dessus, ≈ 33,7 u/s vers un mur ou un plafond (§2.10). |
| « Gust, Push, Macho throw, Grenade deviennent des kills grâce à Verre » | **Conforme à la règle.** Les vitesses natives ne sont pas mesurées †. |
| Concept Carambole : casse différée pendant le Time stop, pendule de Newton avec les clones | **Non implémenté.** Gel complet pendant l'arrêt (§3.2). Seuls les contacts de la bille sont résolus. |
| Concept Verre : flèches brisées sur le verre, piège du recul (vitesse relative de la plateforme) | **Non implémenté** (§3.2). |
| Concept Contour : bobines Tesla « délogées », mines « gardant leur état armé » | **Non spécifique.** Contour relance tout objet libre lent non attaché, sans traitement par type †. |

---

## 6. À vérifier en jeu (priorité pour les synergies)

1. **Corps dans une forme de capacité** (Dash, Roll, Rock, Drill, Meteor ; et Beam s'il change le corps simulé) :
   sont-ils bien détectés par `GameBridge.IsInAbilityForm` (`isInAbility`, contrôleur éteint), et leur forme bien
   localisée par `GameBridge.TryForm` (`GetActivePlayerCollision`, sinon objet de capacité actif), et tuée par la
   collision du même objet (`FormRule`) ? De la réponse
   dépendent la suspension de la bille et l'immunité des formes aux chocs de Carambole, Contour, Soleil et Fatum
   contre les transformations, et le jugement de Verre à la sortie d'une forme.
2. **Vitesses natives** de Dash, Roll, Meteor, Macho throw, Gust, Push, des explosions et du Spike, comparées aux
   seuils de ≈ 30 u/s (dessus) et ≈ 35 u/s (murs et plafonds), ainsi que les vraies valeurs de `maxSpeed` et de
   `jumpStrength`, dont dépendent ces derniers. Ces mesures fixent les vrais combos de Verre.
3. **Décroissance des vitesses écrites** (`selfImposedVelocity`) et **contrôle en l'air**, qui déterminent la
   justesse des fantômes de Fatum et la portée réelle de la crête à l'horizontale.
4. **Couches des objets natifs** (`item`, `Projectile`, `LethalTerrain`) et `IPlatformAttachable` : quels objets
   Contour relance (mines, trou noir, fumée, indicateur de résurrection) et lesquels Carambole percute (classe
   *Item*).
5. **Résurrection et clones** : nouveau *handle* ou non (Fatum garde marquée une cible revenue avant le glas sous le
   même *handle*, Soleil lui rend son ancien cercle), protection à l'apparition, clones avec ou sans capacités.
6. **Time stop** : vitesses conservées pendant l'arrêt, et jugement de Verre à la reprise.
7. **Plateformes cachées** (Blink gun) ou avalées (Black hole) : détruites ou seulement désactivées pour
   `PlatformByHandle` ?
8. **Growth/Shrink ray** : `Player.Scale` et `playerPhysics.radius` changent-ils ? (masse de Carambole, portée de
   Fatum, tolérance de Soleil).
9. **Engine** : moteur fixé à une plateforme (API) ou jetpack (analyse native) ?
10. **Invisibility** : confirmer que les indices de Bopl² trahissent l'invisible, et décider de l'arbitrage (§3.2).
