# Changelog

Toutes les versions de Bopl² sont listées ici. Format inspiré de [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/),
numérotation [SemVer](https://semver.org/lang/fr/).

## [1.0.2] — 2026-12-20

Correction d'intégration après les premiers tests en jeu (Bopl Battle 2.5.1). Les cinq pouvoirs n'apparaissaient pas
dans le menu de sélection. Une fois l'enregistrement déclenché, le jeu ne pouvait instancier aucun d'eux. Cette
version corrige aussi leurs noms et leur place dans la grille de sélection. Les pouvoirs, leurs mécaniques et
leurs effets audiovisuels ne changent pas.

### Corrigé
- **Noms des pouvoirs** : la grille demande le nom d'une capacité à `LocalizationTable.GetText`, avec le nom de
  l'entrée en minuscules (`contour`). La table du jeu n'a pas d'entrée pour Bopl², donc le nom restait vide ou
  brut. Un préfixe répond désormais pour les cinq clés de Bopl², dans le style des étiquettes du jeu :
  `CONTOUR`, `FATUM`, `SOLEIL !`, `CARAMBOLE`, `VERRE`. Ces noms propres sont les mêmes dans toutes les langues.
  Un postfixe exécuté en dernier rétablit ces noms si un autre mod remplace `GetText` en entier. Toute autre clé
  reste au jeu.
- **Place dans la grille** : avec 3 colonnes, les cinq cases de plus ajoutent deux lignes sous une grille qui n'a
  pas de place sous sa dernière ligne. Après la construction de la grille, Bopl² resserre les lignes pour
  qu'elle garde sa hauteur et le pas de ses colonnes. C'est la méthode de CrocAbilities et BindingChains sur la
  2.5.1, qui obtiennent la même mise en page. Les champs privés de la grille sont lus par leur nom et vérifiés une
  fois, jamais par injection Harmony : un champ manquant ferait échouer tous les patchs suivants de
  `AbilityGrid.Awake`, y compris ceux des autres mods.
- **Index en ligne** : l'objet modèle de chaque pouvoir s'appelait `Bopl2_Contour`… Or l'hôte d'une partie en
  ligne transmet une capacité par la position, dans la liste, du nom de cet objet (`IndexOf`). Il obtenait −1,
  envoyé comme 255. L'objet porte maintenant exactement le nom de l'entrée (`Contour`…). C'est ce que font les mods
  de capacités publiés, et quatre mods publiés réimplémentent la recherche de l'hôte de cette façon.
- **« The script 'Bopl2.Powers.ContourAbility' could not be instantiated! » / `cannot add ContourAbility`** : dans
  Bopl Battle 2.5.1, l'interface `IPlayerIdHolder` déclare trois méthodes : `GetPlayerId()`, `SetPlayerId(int)` et
  `Material GetPlayerMaterial()`. `PowerAbility`, la classe de base commune aux cinq pouvoirs, n'implémentait pas la
  troisième. Mono refuse alors de charger les classes concrètes (« VTable setup … failed »), Unity renvoie `null`
  depuis `AddComponent`, et l'enregistrement s'arrête. Contour échouait le premier, mais les cinq pouvoirs étaient
  touchés. `PowerAbility.GetPlayerMaterial()` renvoie désormais le matériau du joueur (`info.playerMaterial`), comme
  le font toutes les capacités publiées qui implémentent cette interface. L'héritage d'`AbilityMonoBehaviour`, les
  surcharges, les méthodes abstraites et le constructeur ont été comparés à `RippleAbility` (CrocAbilities 1.8.2),
  une capacité publiée créée de la même façon : aucun autre écart.
- **Origine : les stubs de l'API du jeu.** `tools/ApiSurface` ne connaissait les membres d'une interface que par
  les appels faits à travers elle. Aucun mod n'appelle `GetPlayerMaterial` via `IPlayerIdHolder`, donc le stub
  déclarait une interface à deux membres et la compilation ne pouvait pas signaler l'oubli. Le générateur relève
  désormais aussi les membres que les mods publiés *implémentent* (implémentations explicites, et implicites
  quand l'interface est sans ambiguïté, y compris lorsqu'une classe dérivée du même mod pourrait
  utiliser la méthode). Les cas ambigus sont signalés et jamais devinés. Le stub régénéré déclare
  les trois membres, et la compilation de 1.0.1 contre lui échoue avec CS0535 sur `GetPlayerMaterial`. La
  régénération ajoute 22 membres d'interface ; seuls ceux d'`IPlayerIdHolder` concernent un type de Bopl².
- **Pouvoirs absents du menu** : depuis Bopl Battle 2.4.3, le jeu détruit au démarrage l'objet « manager » de
  BepInEx quand `BepInEx.cfg` contient `HideManagerGameObject = false`, la valeur par défaut de BepInExPack 5.4.2305.
  Le composant de Bopl² était détruit avec lui. Sa méthode `OnDestroy` retirait alors tous les hooks
  (`UnpatchSelf`), sans aucune erreur, et la recherche périodique de la liste des capacités, placée dans son
  `Update`, ne s'exécutait plus. Bopl² ne retire plus jamais ses hooks. Son travail par image (recherche de la
  liste, effets visuels, outils de développement) tourne sur un objet caché qui lui est propre, créé comme le manager
  caché de BepInEx et recréé par les hooks s'il était détruit. Bopl² fonctionne quel que soit ce réglage.
- **Ciblage de la liste des capacités** : la liste est d'abord prise là où le jeu la référence
  (`SteamManager.abilityIconsFull`, puis la liste que lit la grille ou le sélecteur en construction), avant les listes
  chargées. Le repli structurel ne s'arrêtait plus sur une liste plus grande sans rapport (cosmétiques…) : il
  retient la plus grande liste qui contient les capacités natives, jamais celle de la version gratuite.
- Nouveau déclencheur au démarrage (`SteamManager.Awake`). La grille (`AbilityGrid.Awake`) et les sélecteurs
  (`SelectAbility.Awake`) vérifient la liste qu'ils lisent : ils y ajoutent les pouvoirs si besoin, dans le même ordre,
  et reconstruisent un modèle que le jeu aurait détruit.

### Ajouté
- Journal des menus, une ligne par sujet : `Bopl² names: …` donne le nom rendu par Bopl² et, pour comparaison,
  celui du jeu pour Dash ; `Bopl² grid: …` donne les rangées avec et sans Bopl², la taille des cases et la
  position du bas de la grille. L'erreur d'installation d'un hook donne aussi la cause la plus interne, que
  l'enveloppe de HarmonyX (« IL Compile Error ») masque.
- Tests des noms (casse de la clé, autres clés laissées au jeu, indépendance de la culture du système), de la
  mise en page (rangées avec et sans Bopl², pas resserré, aucune injection de champ) et du nom de l'objet
  modèle. Chacun échoue si l'on retire la correction correspondante (sept mutations vérifiées).
- **Contrôle des composants au chargement** : Bopl² vérifie que le jeu peut charger les cinq composants de
  pouvoir avant de toucher aux menus. En cas d'échec, l'erreur nomme le membre manquant (par exemple
  `not implemented: IPlayerIdHolder.GetPlayerMaterial`). Bopl² reste alors désactivé plutôt que de mettre dans le
  menu des pouvoirs que le jeu ne peut pas créer. Si tout va bien, la ligne de chargement se termine par
  `power components load`.
- Journal explicite de l'enregistrement, chaque étape une seule fois (lignes `Bopl² registration: …`) :
  - premier déclencheur atteint ;
  - liste introuvable, avec l'inventaire des listes en mémoire ;
  - origine de la taille des icônes, et accord du `IndexOf` du jeu avec la recherche exacte de Bopl² ;
  - ajout, avec la liste utilisée, la façon dont elle a été trouvée, le nombre d'entrées et l'index de chaque
    pouvoir ;
  - liste lue par chaque menu ;
  - liste de la version gratuite laissée intacte ;
  - démarrage du `Runner` caché.

  Bopl² ne lit pas si le joueur possède le jeu complet : c'est une information de compte.
- `RegistrationRules` (règles sans Unity) et `RegistrationTests.cs` : choix de la liste, ordre des entrées,
  recherche exacte, plus des vérifications statiques du cycle de vie (aucun `UnpatchSelf`, aucun travail par image
  sur le composant `Plugin`, `Runner` caché). Chaque test échoue si l'on réintroduit le défaut correspondant.
- Tests de l'échec d'instanciation :
  - le stub déclare les trois membres d'`IPlayerIdHolder` ;
  - `PowerAbility` implémente chaque membre des interfaces du jeu qu'elle déclare ;
  - le diagnostic nomme le membre manquant d'une classe de base émise à l'exécution sans lui, comme `PowerAbility`
    en 1.0.1 ;
  - quand le runtime refuse un composant (refus simulé), le contrôle échoue et nomme le pouvoir et le membre
    manquant ; une erreur inattendue ne donne qu'un avertissement ;
  - `Plugin` reste désactivé si le contrôle échoue (vérification statique du source).

  Retirer la méthode, la ligne du stub, le passage à l'échec ou la liste des membres manquants fait échouer le
  test correspondant. Le refus réel par le runtime ne se produit que sous Mono, qui charge une classe au moment où
  on l'initialise : il est vérifié à la main (ci-dessous), pas par les tests automatiques.

### Vérifié hors du jeu
- Avec Mono 6.8, le runtime de la famille de celui d'Unity : le `Bopl2.dll` de la 1.0.1, chargé contre un
  `Assembly-CSharp` dont `IPlayerIdHolder` a trois membres, échoue sur les cinq pouvoirs. Le journal de Mono indique
  `no implementation for interface method IPlayerIdHolder::GetPlayerMaterial() in class Bopl2.Powers.ContourAbility`.
  Le `Bopl2.dll` de la 1.0.2 charge les cinq. Le contrôle de la 1.0.2, exécuté sous Mono sur une variante compilée sans
  cette méthode, nomme `IPlayerIdHolder.GetPlayerMaterial`. Avec CoreCLR, la 1.0.1 échoue et la 1.0.2 charge
  aussi, mais CoreCLR refuse la classe dès qu'on la nomme, avant le contrôle. Cet `Assembly-CSharp` est le
  stub, pas le jeu.
- Noms : sous Mono, avec le HarmonyX livré par BepInExPack 5.4.2305 (2.9.0), le patch de Bopl² installé sur le
  `LocalizationTable` du stub donne `CONTOUR`, `FATUM`, `SOLEIL !`, `CARAMBOLE` et `VERRE`, quelle que soit la
  casse de la clé. Les autres clés vont au code du jeu, et les noms tiennent face à un mod qui remplace `GetText`.

### Non vérifié
- Aucun test en jeu n'a pu être fait dans l'environnement de développement. Le diagnostic repose sur les journaux
  fournis et sur des mods publiés qui fonctionnent sur la 2.5.1 ; le correctif doit être confirmé en jeu.
- Sans le jeu complet, les pouvoirs apparaîtront probablement dans la grille mais verrouillés : ils viennent après
  les capacités natives de la liste complète, au-delà de la taille de la liste gratuite. Bopl² ne lit pas la
  possession du jeu. La ligne `added 5 powers` seule ne prouve donc pas qu'ils sont sélectionnables.
- Noms : la casse des étiquettes natives n'est pas établie. Les indices concordants montrent des majuscules, et
  le journal compare le nom de Dash donné par le jeu avec ceux de Bopl². Les menus qui lisent le nom de l'entrée
  sans passer par `GetText` afficheront `Contour`.
- Grille : la formule native de mise en page (nombre de colonnes, taille des cases) est reconstruite à partir de
  mods publiés, et la mise en page de Bopl² lit les colonnes et la taille du panneau à l'exécution. Si le jeu
  ne réapplique pas l'échelle des cases à chaque image, Bopl² l'applique une fois. La navigation vers et depuis
  la dernière ligne incomplète est celle du jeu, comme avec CrocAbilities (37 cases), et n'a pas été testée.
  Le sélecteur entre les manches a sa propre mise en page et n'a pas été examiné.
- Un mod de capacités enregistré *après* Bopl² qui fait sa propre mise en page peut compter Bopl² dans sa
  grille de base. Avec CrocAbilities dans l'ordre habituel, sa mise en page passe après celle de Bopl² et range
  toutes les cases dans la hauteur de la grille native.

## [1.0.1] — 2026-12-20

Corrections issues de la revue adverse de la 1.0.0. Aucun concept, aucune direction artistique ni aucun équilibrage
ne change. Chaque correction a son test de non-régression (`tests/Bopl2.Simulation.Tests/RegressionTests.cs`).

### Corrigé
- **Plateformes qui changent de taille** (rayons de croissance, animations de niveau) : le jeu garde un corps posé
  à sa fraction du contour, mais les cercles de Soleil, les fantômes de Fatum et le point d'impact de Contour
  gardaient leur abscisse curviligne. Ils glissaient donc : un slime immobile pouvait être pris par Soleil, ou
  échapper au glas de Fatum. Ils gardent désormais leur fraction du contour (`SurfaceCoord.Rescale`).
- **Verre et l'ordre de lancement** : un corps qui s'écrasait sur la vitre au moment où un autre pouvoir le
  projetait (front de Contour) éclatait ou survivait selon le pouvoir lancé en premier. Les atterrissages sont
  maintenant jugés dans une passe `Effect.EarlyStep`, sur l'état laissé par le jeu, avant que les pouvoirs ne
  déplacent qui que ce soit. Un front de Contour ne projette plus un corps qui vient d'éclater dans le même *tick*.
- **Mort d'un corps dans une forme native** : une forme localisée par son objet de capacité était vue comme
  vulnérable, mais la mort passait par la collision active, absente ou appartenant au contrôleur éteint. La mort
  échouait : Fatum comptait une fuite, Soleil réessayait à chaque *tick*, Verre n'affichait qu'une fissure.
  Position, mort et protection viennent maintenant du même objet (`FormRule`) ; une forme qu'aucune mort ne peut
  atteindre est rapportée invulnérable.
- **Traînée d'alerte de Verre** : elle comparait la vitesse au seul seuil d'un dessus, alors que le seuil dépend
  de la surface. Une chute terminale avec dérive, un saut en courant ou un saut mural l'affichaient sans jamais
  pouvoir briser le verre. Elle marque désormais exactement les vitesses qui peuvent briser contre une surface
  (présentation seulement).

### Technique
- Les vitesses par défaut de `PlayerPhysics` utilisées par Verre (19 et 30 u/s) sont dans `Tuning.Verre`, et les
  commentaires des facteurs de bris décrivent la règle réelle.
- `tools/ApiSurface` a son fichier de verrouillage des paquets : lancer l'outil ne laisse plus de fichier non suivi
  qui bloquerait `build.sh`.

### Toujours non corrigé (connu)
- Sur les coins arrondis et les surfaces inclinées, le seuil de bris de Verre (≈ 45–50 u/s) dépasse la vitesse
  maximale d'une bille Carambole (45 u/s) : ce combo n'y tue pas. Le corriger change l'équilibrage, à décider après
  les tests en jeu.
- La bille Carambole s'arrête (cooldown lancé) si son lanceur disparaît un seul *tick* entre deux formes natives ;
  à confirmer en jeu avant d'y toucher.
- Fatum prédit une forme native qui roule au sol comme si elle était en l'air, et son fantôme dépasse un peu la
  cible dans les virages arrondis (≈ 1,2 u sur un quart de tour).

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
