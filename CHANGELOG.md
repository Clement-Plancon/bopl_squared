# Changelog

Toutes les versions de Bopl² sont listées ici. Format inspiré de [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/),
numérotation [SemVer](https://semver.org/lang/fr/).

## [1.0.0] — 2026-12-20

Première version.

### Pouvoirs
- **Contour** : frappe de plateforme. Deux fronts parcourent le contour réel de la plateforme (bords et dessous
  compris), projettent slimes et objets, et forment une crête en geyser à l'opposé du point d'impact. Lancé en
  l'air, le pouvoir frappe la plateforme située sous le lanceur (portée 7,5 u). Cooldown 7 s.
- **Fatum** : impulsion de 10,5 u qui marque les ennemis. Pour chaque cible, un fantôme est placé à sa position
  prédite dans 1,2 s, d'après la gravité et la traînée natives ou son déplacement le long de la surface. Au glas,
  une cible restée sur son fantôme est frappée. Le pouvoir rate s'il n'y a aucune cible (remboursement : 1,5 s).
  Cooldown 8 s.
- **Soleil !** : décompte de 1,5 s en trois carillons, puis l'Œil regarde pendant 1,2 s. Chaque corps a un cercle
  de craie (tolérance 0,75 u) qui suit sa plateforme, et un corps qui en sort est pris. Le lanceur est concerné
  aussi. Un seul Œil peut exister à la fois. Le regard suspend les comptes à rebours de Fatum. Cooldown 15 s.
- **Carambole** : statut de bille pendant 4 s, avec trois chocs élastiques (restitution 1,1, vitesse de sortie
  plafonnée à 45 u/s). Les chocs touchent les slimes et les objets. Un nouvel appui termine le statut. Le cooldown
  de 7 s commence à la fin du statut, quelle qu'en soit la raison (y compris la mort du lanceur). Dans une forme
  de capacité native (Dash, Roulade…), la bille est suspendue sans perdre de charge. Un frappeur au sol presque
  arrêté par le choc garde l'appui et ne conserve que le reste de sa vitesse le long du sol (moins de 4 u/s).
- **Verre** : vitrifie pour 6 s la plateforme visée (portée 14 u). Le seuil de bris suit la surface touchée : c'est
  1,18 fois le plus fort impact que le slime puisse produire seul contre elle (chute terminale réelle sur un
  dessus, saut contre un plafond, course ou saut mural contre un côté, mélange des deux sur un coin), et au moins
  20 u/s. Une chute, même de très haut et en dérivant, ne brise jamais le verre. Un impact au-dessus de ×1,04
  fissure le verre sans danger, en guise d'avertissement. Un seul verre par lanceur. Cooldown 9 s.

### Identité audiovisuelle
- Cinq icônes originales, ainsi que l'icône du paquet, générées par code (`tools/assetgen/icongen.py`).
- Effets visuels propres à chaque pouvoir, avec anticipation, courbes d'animation, traînées proportionnelles à la
  vitesse, hit-pause visuelle et dissipation progressive. Tout est rendu par lots (aucune allocation par frame).
- 26 sons synthétisés par code (`tools/assetgen/sfxgen.py`), avec un mixage par son (polyphonie, intervalle
  minimal, priorité, panoramique) et des boucles par effet.
- Options d'accessibilité : densité des effets, tremblement d'écran, éclairs atténués.

### Technique
- Cœur de simulation déterministe en virgule fixe, séparé de la présentation et accroché au *tick* lockstep du jeu.
- Nettoyage complet à chaque chargement de niveau. Gestion des morts, des clones, de l'invulnérabilité, des
  plateformes mobiles ou détruites, et de l'arrêt du temps.
- Injection des pouvoirs dans la liste maîtresse des capacités, dans un ordre fixe et en « tout ou rien » : les
  index sont identiques en ligne.
- Les corps dans une forme de capacité native restent visibles par les pouvoirs (Soleil, Fatum, Verre), qui ne
  modifient jamais leur vitesse.
- Outils de développement locaux en lecture seule, désactivés par défaut et toujours inactifs en ligne.
- Tests unitaires de la simulation et build reproductible (`build.sh`) qui produit un ZIP Thunderstore
  déterministe : arbre de travail propre exigé, paquets NuGet verrouillés par empreinte, sources NuGet limitées et
  associées à chaque paquet, chemins de build retirés de la DLL, commit des sources noté dans `BUILDINFO.txt`.

### Limites connues
- Cette version n'a pas été testée dans le jeu : seuls les tests unitaires, la compilation contre les signatures
  de l'API et des relectures statiques ont été faits. Voir `docs/TECHNICAL.md`, section 9.
- Tous les joueurs d'une partie en ligne doivent avoir la même version de Bopl².
