# 1. Analyse des pouvoirs natifs

> Source : connaissance du jeu, lecture des 310 mods publiés sur Thunderstore (métadonnées et code décompilé
> des appels qu'ils font au jeu) et de la liste d'abilities que ces mods manipulent. Aucun fichier du jeu n'a
> été lu ni redistribué.

## 1.1 Inventaire par verbe

| Famille | Pouvoirs natifs | Verbe | Fenêtre de contre-jeu |
|---|---|---|---|
| Mobilité | Dash, Engine (jetpack), Roll, Grappling hook, Blink-teleport, Teleport | se déplacer, se repositionner | trajectoire visible, fin de mouvement prévisible |
| Projectiles | Bow (flèches), Grenade, Missile (pilotable), Mine, Smoke, Meteor (piqué) | toucher à distance | temps de vol, trajectoire balistique |
| Contrôle de zone | Spike, Tesla coil, Black hole, Platform, Smoke | interdire / créer du terrain | télégraphe (pointe qui sort, bobines visibles) |
| Transformations | Rock, Roll, Drill, Invisibility, Growth/Shrink ray, Duplicator | changer son corps (ou celui d'un autre) | silhouette changée, durée limitée |
| Physique pure | Gust, Push, Macho throw, Magnet gun | pousser / saisir / lancer | portée courte, angle |
| Temps | Time stop | geler le monde | longue charge, son et voile caractéristiques |
| Méta | Revive, Random | seconde vie, hasard | point de réapparition visible |

## 1.2 Ce qui fait la qualité d'un pouvoir natif

1. **Un verbe, une silhouette, un son.** On reconnaît une grenade, une flèche ou un trou noir en une
   fraction de seconde, même au milieu d'un chaos à quatre joueurs.
2. **Tout est un objet physique qui interagit avec tout le reste.** Les flèches poussent les plateformes, le
   trou noir avale les grenades et grossit, Gust repousse la fumée et les trous noirs, le Beam se réfléchit,
   Time stop gèle tout. C'est la source principale des situations émergentes du jeu.
3. **Un coup suffit à tuer.** La lisibilité et les fenêtres de réaction comptent donc plus que les dégâts :
   chaque pouvoir dangereux a un télégraphe (charge du Beam, pointe du Spike, mèche de la grenade).
4. **Les combinaisons à 2-3 emplacements.** Grenade + Gust, Rock + Meteor, Grappling + Bow… La profondeur vient
   du croisement de verbes simples, pas de la complexité d'un pouvoir isolé.
5. **Rythme.** Des recharges de 2 à 12 s et des effets courts (≤ 6 s) : rien ne s'installe durablement, la
   carte se « réinitialise » sans cesse.

## 1.3 Espaces de design encore libres

L'écosystème de mods couvre déjà les idées évidentes (portails, échange de position, retour dans le temps,
gravité inversée, bouclier miroir, glace, glu, aimants, trampoline, vent…, voir la liste complète en annexe
A). En croisant les verbes natifs et ces mods, plusieurs axes restent inexplorés :

* **Lire l'élan plutôt que la position** : aucun pouvoir ne fait de la *vitesse* d'un bopl (sa trajectoire
  future) la cible.
* **La surface des plateformes comme milieu de propagation** : les bopls marchent sur tout le contour des
  rectangles arrondis (murs, plafonds), mais rien ne *voyage* le long de ce contour.
* **Les collisions entre corps** : les bopls se touchent sans conséquence ; le transfert de quantité de
  mouvement est un verbe physique absent.
* **Courber l'espace sans attirer** : tous les champs existants attirent, repoussent ou suppriment la
  gravité ; aucun ne *fait tourner* les vitesses.
* **Des règles temporaires lisibles** (« qui bouge meurt », « le plus bas perd ») qui transforment le jeu de
  tous pendant quelques secondes sans ajouter d'objet.

Ces axes guident la génération de concepts (section 2).
