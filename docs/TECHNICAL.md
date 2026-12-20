# Bopl² — Documentation technique

Ce document décrit l'environnement, l'architecture, les points d'accroche dans le jeu, les règles de déterminisme,
le pipeline de build et l'état réel des tests de Bopl² 1.0.2.

## 1. Environnement cible

| Élément | Valeur | Source |
|---|---|---|
| Jeu | Bopl Battle (Steam) | — |
| Moteur | Unity 2022.3.60f1, *scripting backend* Mono | en-têtes des assemblies du jeu |
| Chargeur de mods | BepInEx 5 — paquet Thunderstore `BepInEx-BepInExPack-5.4.2305` | dépendance déclarée dans `packaging/manifest.json` |
| Patching | HarmonyX (fourni par BepInEx 5) | — |
| Cible de compilation | `netstandard2.1`, C# 9 | `src/Bopl2/Bopl2.csproj` |
| Gestionnaire de mods | Thunderstore Mod Manager / r2modman (ZIP standard Thunderstore) | `build.sh`, `tools/package.py` |
| Outils de build | git (dans un clone du dépôt), .NET SDK 8+, Python 3 avec `numpy` et `pillow` | `build.sh` |

Les types du jeu (`Updater`, `SlimeController`, `PlayerPhysics`, `StickyRoundedRectangle`, `BoplFixedMath.Fix`…)
viennent d'`Assembly-CSharp.dll`. Pour compiler sans le jeu installé, le dépôt contient des **stubs de signatures**
(`lib/GameStubs/Generated/Assembly-CSharp.cs`, générés par `tools/ApiSurface`). Ils ne contiennent aucun code du
jeu (chaque corps vaut `throw null`), servent uniquement à la compilation et ne sont jamais livrés.

Le générateur lit les références (types, membres appelés) et les implémentations des mods publiés. Les membres
d'une interface du jeu viennent de deux sources : les appels faits à travers elle, et les méthodes qui
l'implémentent dans les mods. Pour ces dernières, le générateur retient les implémentations explicites, et les
implicites quand l'interface est la seule déclarée par le type et qu'aucun type du même mod n'en dérive. Les cas ambigus
sont signalés sur la sortie d'erreur et jamais devinés. Jusqu'à la 1.0.1, seuls les appels comptaient : le stub
d'`IPlayerIdHolder` n'avait que deux de ses trois membres, `PowerAbility` compilait sans `GetPlayerMaterial()`, et
le jeu ne pouvait instancier aucun pouvoir. Le stub reste une reconstruction : une interface que personne
n'implémente ni n'appelle peut encore être incomplète. Pour régénérer, `tools/ApiSurface` prend le dossier des
DLL de mods publiés, le dossier de sortie et `overrides.txt` :

```bash
cd tools/ApiSurface && dotnet run -c Release -- <dossier-des-dll-de-mods> ../../lib/GameStubs/Generated overrides.txt
```

Avant une publication, il faut compiler contre le vrai jeu :

```bash
BOPL_GAME_DIR="/chemin/vers/Bopl Battle" ./build.sh
```

L'analyse des pouvoirs natifs et des mécanismes du jeu (gravité, mort, *tick*, liste des capacités) est dans
[`docs/design/01_native_analysis.md`](design/01_native_analysis.md).

## 2. Arborescence

```
src/Bopl2.Simulation/      cœur de simulation déterministe (aucune dépendance Unity, aucun flottant)
  Math/                    F (virgule fixe Q31.32), FV2, DetRandom
  Core/                    PowerWorld, Effect, IGameView/SlimeView, SurfaceAnchor, SurfaceCoord, FxEvents, Tuning, Casting
  Powers/                  Contour, Fatum, Soleil, Carambole, Verre (règles de jeu)
src/Bopl2/                 plugin BepInEx (un seul Bopl2.dll, la simulation y est compilée)
  Core/                    Plugin (point d'entrée), Runner (mise à jour par image), Bopl2Config (préférences locales)
  Bridge/                  GameBridge, BridgeView : SEUL code qui lit/écrit les objets du jeu
  Registry/                PowerRegistry (injection dans la liste des capacités), MenuIntegration (noms, grille),
                           RegistrationRules, PowerAbility, SimHost
  Powers/                  PowerCatalog : la liste unique des cinq pouvoirs
  Fx/                      FxDirector, FxBatch (maillages dynamiques), FxParticles, FxDraw, IconFactory
  Fx/Presenters/           un presenter par pouvoir (VFX + déclenchement des sons)
  Audio/                   Sfx (lecture, boucles, polyphonie, panoramique), SoundTable (mixage)
  Dev/                     DevTools (overlay local en lecture seule)
tests/Bopl2.Simulation.Tests/  tests xUnit de la simulation contre un faux jeu (FakeGame, TestArena)
tools/assetgen/            générateurs d'assets : fxgen.py (textures FX), icongen.py (icônes), sfxgen.py (sons)
tools/ApiSurface/          générateur des stubs de signatures
tools/package.py           ZIP Thunderstore déterministe
assets/                    sorties des générateurs (embarquées dans la DLL)
packaging/                 manifest.json et icon.png Thunderstore
docs/                      game design, matrice de synergies, direction artistique, analyse native, ce document
```

## 3. Architecture

```
            ┌──────────────────────────── jeu (Bopl Battle) ────────────────────────────┐
            │ Updater.TickSimulation (lockstep)      AbilityMonoBehaviour.EnterAbility   │
            └──────┬──────────────────────────────────────────┬──────────────────────────┘
     prefix/postfix│                                          │ appui sur la touche
                   ▼                                          ▼
              SimHost.Step ◄────────── CastCommand ───── PowerAbility (aucun état de jeu)
                   │
                   ▼
   ┌─────── Bopl2.Simulation (déterministe, virgule fixe) ───────┐
   │ PowerWorld ─ effets ─ IPowerLogic ─ Tuning                   │
   │      │ lit/écrit via IGameView      │ émet des FxEvent       │
   └──────┼──────────────────────────────┼───────────────────────┘
          ▼                              ▼ (file à sens unique)
     BridgeView/GameBridge          FxDirector → Presenters → FxBatch / FxParticles / Sfx
     (objets du jeu)                (présentation : flottants, temps Unity, jamais relue par la simulation)
```

**Séparation simulation / présentation.** Toute règle de jeu est dans `Bopl2.Simulation`, un projet qui ne
référence ni Unity ni le jeu : il ne peut physiquement pas lire un flottant de Unity, l'heure ou une
préférence locale. Il voit le jeu uniquement à travers l'interface `IGameView` (implémentée par `BridgeView`). Les
*presenters* lisent l'état public des effets et une file d'événements (`FxEvent`) ; ils n'écrivent jamais dans la
simulation. Le projet de tests compile ce même cœur contre un faux jeu.

**Cycle de vie d'un pouvoir.**
1. Le jeu instancie le *template* de la capacité (un `GameObject` portant une sous-classe de `PowerAbility`) pour
   chaque slime et chaque emplacement, puis appelle `EnterAbility` quand le joueur appuie sur la touche et que la
   capacité est prête. Cela se produit dans le *tick* de simulation du jeu, de façon identique chez tous les pairs.
2. `PowerAbility` construit un `CastCommand` (position du corps en `Fix`, visée, équipe, emplacement, clé de
   lanceur stable) et appelle `PowerWorld.Cast`. Le composant ne garde aucun état de jeu : clones, résurrections,
   capacités ramassées et redémarrages de manche sont sûrs par construction.
3. La logique du pouvoir crée un `Effect` ou rate (« fizzle »). Le résultat `CastResult` dit au jeu s'il doit
   lancer le cooldown maintenant (`Cooldown`) ou non (`NoCooldown` : la simulation le lancera elle-même plus tard,
   via `IGameView.StartCooldown`, ou fixera un petit cooldown de remboursement via `SetCooldownRemaining`).
4. À chaque *tick*, après celui du jeu, `PowerWorld.Step` relit l'état des slimes (`SlimeView`). Une première
   passe, `Effect.EarlyStep`, juge ce que la physique du jeu vient de faire, avant qu'un pouvoir ne déplace qui que
   ce soit : Verre y juge les atterrissages sur la vitre, si bien qu'un corps qu'un autre pouvoir projette dans le
   même *tick* (front de Contour, bille) est jugé quel que soit l'ordre de lancement. `PowerWorld.Step` avance
   ensuite les effets dans leur ordre de création. Ils agissent par `IGameView` (tuer, via le chemin de mort natif) et par
   `PowerWorld` (lancer un slime, fixer sa vitesse au sol) : le monde retient chaque vitesse écrite pendant le
   *tick*, et l'instantané est relu avant l'effet suivant.
5. Une dernière passe, `Effect.LateStep`, donne à chaque effet l'état de fin de *tick* (vitesses écrites comprises) :
   Verre y mémorise les vitesses avant atterrissage, si bien qu'une règle ne dépend jamais de l'ordre dans lequel
   les effets ont été créés.
6. Un effet se termine une seule fois (`Effect.End`, raison `Expired`, `Resolved`, `Cancelled` ou `Reset`).

**Les cinq pouvoirs dans le code** (`src/Bopl2.Simulation/Powers`) :

| Pouvoir | Logique | Effet | Mécanisme central |
|---|---|---|---|
| Contour | `ContourLogic` | `ContourWave` | deux fronts parcourent le périmètre de la plateforme (abscisse curviligne), projettent ce qu'ils touchent |
| Fatum | `FatumLogic` | `FatumMark` | prédiction déterministe de la position future (`FatePredictor`), frappe au glas si la cible est sur son fantôme |
| Soleil ! | `SoleilLogic` | `SoleilEye` | décompte, puis regard : tout corps qui sort de son cercle (`SurfaceAnchor`) est pris ; suspend Fatum (`HoldsFate`) |
| Carambole | `CaramboleLogic` | `CueBall` | collisions élastiques balayées (racine du premier contact), trois charges, verrou par paire |
| Verre | `VerreLogic` | `GlassPane` | vitesse d'impact comparée, selon la normale de la surface touchée, au plus fort impact que le slime puisse produire seul (chute terminale réelle, saut, course) |

Toutes les constantes de gameplay sont dans `Core/Tuning.cs`, et nulle part ailleurs.

## 4. Points d'accroche dans le jeu (Harmony)

| Cible | Type | Rôle | Critique |
|---|---|---|---|
| `Updater.TickSimulation(Fix)` | préfixe + postfixe | note la durée du *tick* et ouvre la fenêtre de simulation, puis avance `PowerWorld` d'un *tick* après celui du jeu | oui |
| `Updater.PreLevelLoad()` | préfixe | nettoyage complet avant chaque chargement de niveau (manche, redémarrage, menu) ; recrée le `Runner` s'il a été détruit | oui |
| `SteamManager.Awake()` | postfixe | ajoute les cinq pouvoirs à la liste maîtresse dès le démarrage | non |
| `AbilityGrid.Awake()`, `SelectAbility.Awake()` | préfixe | ajoute les pouvoirs s'ils n'y sont pas encore, **avant** que la grille construise ses cases, puis vérifie la liste que lit le menu | non |
| `AbilityGrid.Awake()` | postfixe (priorité la plus haute, donc exécuté en premier) | resserre les lignes pour que la grille garde sa hauteur avec les cinq cases de plus | non |
| `LocalizationTable.GetText(string, Language)` | préfixe + postfixe (exécuté en dernier) | donne le nom des cinq pouvoirs (`CONTOUR`, `FATUM`, `SOLEIL !`, `CARAMBOLE`, `VERRE`) ; toute autre clé est laissée au jeu | non |
| `AbilityReadyIndicator.SetSprite(Sprite, bool)` | postfixe | restaure les bornes du cercle de cooldown sur nos icônes | non |

Les slimes ne sont pas enregistrés par un hook : le pont et la présentation les lisent dans la liste de mise à jour
du jeu (`Updater.updatables`), qui ne garde aucun corps détruit.

**Cycle de vie du plugin.** Depuis Bopl Battle 2.4.3, le jeu détruit au démarrage l'objet « manager » de BepInEx
(et donc le composant `Plugin`) quand `BepInEx.cfg` contient `HideManagerGameObject = false`, la valeur livrée par
BepInExPack 5.4.2305 (constat publié avec le paquet Thunderstore *FixedConfig*, dont dépend par exemple Bopl Reborn,
écrit pour la 2.5.1). En 1.0.1, `Plugin.OnDestroy` appelait `harmony.UnpatchSelf()` : tous les hooks disparaissaient
sans erreur, et la recherche périodique de la liste, placée dans `Plugin.Update`, ne s'exécutait plus. C'est la
cause la plus probable des pouvoirs absents du menu en 1.0.1. Depuis la 1.0.2, `Plugin` ne retire jamais ses hooks
et ne fait aucun travail par image. Ce travail (recherche de la liste, présentation `FxDirector`, outils de
développement) tourne sur `Runner`, un objet caché créé comme le manager caché de BepInEx
(`HideFlags.HideAndDontSave` + `DontDestroyOnLoad`), que les hooks de menu et de chargement de niveau recréent s'il
venait à être détruit. Bopl² ne dépend donc plus de ce réglage de BepInEx.

Chaque classe de patch est installée séparément. Si un des deux patchs critiques échoue (mise à jour du jeu),
`Plugin.Healthy` passe à faux et Bopl² ne s'ajoute pas à la liste des capacités : on n'offre jamais de pouvoirs à
moitié fonctionnels.

**Chargement des composants de pouvoir.** Les cinq pouvoirs dérivent de `PowerAbility`
(`AbilityMonoBehaviour`, `IPlayerIdHolder`). Si une méthode d'une interface du jeu ou une méthode abstraite héritée
n'est pas implémentée, Mono refuse de charger la classe (« VTable setup … failed »). Unity ne le signale qu'à
`AddComponent` (« The script … could not be instantiated! »), qui renvoie alors `null`. C'est ce qui s'est passé avec
la 1.0.1 sur la 2.5.1, pour les cinq pouvoirs. Au chargement, `PowerRegistry.CheckPowerTypes()` fait charger chaque
composant (`RegistrationRules.LoadProblem`, `RuntimeHelpers.RunClassConstructor`). En cas d'échec, il journalise
les membres que `PowerAbility` n'implémente pas et laisse Bopl² désactivé (`Healthy = false`).

**Injection dans la liste des capacités.** Tous les systèmes du jeu liés aux capacités (sélection du personnage,
choix entre les manches, aléatoire, capacités lâchées, clones, salons en ligne) lisent une seule ressource
`NamedSpriteList` (« AbilityIcons »). Les salons en ligne échangent les capacités sous forme d'**index** dans
cette liste. Bopl² y ajoute ses cinq entrées, une seule fois et **toujours dans le même ordre**
(`PowerCatalog.Register`) : les index sont identiques chez tous les joueurs qui ont Bopl². Cet ordre ne doit
jamais changer après une publication ; on ne peut qu'ajouter à la fin. L'ajout est « tout ou rien » : icônes et
modèles sont construits d'abord, la liste n'est modifiée que si les cinq existent. Un échec est journalisé une
seule fois et Bopl² reste absent pour la session (pas d'ensemble partiel, pas de boucle de réessais).

Où se trouve la liste (établi en lisant des mods publiés qui fonctionnent sur la 2.5.1, le code du jeu n'étant pas
disponible) : `SteamManager.abilityIconsFull` la référence ; la grille de sélection (`AbilityGrid.abilityIcons`) et
les sélecteurs d'emplacement (`SelectAbility.abilityIcons`) pointent vers le même asset, et la grille dispose ses
cases à partir de lui dans son `Awake`. `PowerRegistry` cherche la liste dans cet ordre : `SteamManager.abilityIconsFull`,
la liste du menu en cours de construction, puis les listes chargées (l'asset « AbilityIcons », sinon la plus grande
liste qui contient Dash et Grenade et n'est pas la liste de la version gratuite). Cette dernière règle est dans
`RegistrationRules`, sans Unity, testée unitairement. La liste de la version gratuite (`abilityIcons_demo`) n'est jamais
modifiée. Les noms sont comparés par une recherche exacte de Bopl² ; le journal indique si le `IndexOf` du jeu donne le
même résultat. Chaque menu vérifie que sa liste contient les pouvoirs (et les y ajoute, dans le même ordre, si le jeu
lui donnait une autre liste) et reconstruit un modèle que le jeu aurait détruit.

Chaque étape est journalisée **une seule fois** (lignes `Bopl² registration: …`) : premier déclencheur atteint,
liste introuvable (avec l'inventaire des listes en mémoire), origine de la taille des icônes, ajout
(`Bopl²: added 5 powers to the ability list '…' (found via …; n → n+5 entries): Contour #…, …`), liste lue par
chaque menu avec les index des pouvoirs, liste gratuite laissée intacte. Bopl² ne lit pas si le joueur possède le jeu
complet : c'est une information de compte.

**Nom de l'objet modèle.** Chaque pouvoir a un objet modèle (`NamedSprite.associatedGameObject`), que le jeu
instancie pour chaque slime. Depuis la 1.0.2, cet objet porte exactement le nom de l'entrée de la liste (`Contour`…).
En ligne, l'hôte transmet une capacité sous la forme `NamedSpriteList.IndexOf(nom de l'objet de capacité du
joueur)` (quatre mods publiés réimplémentent ainsi `HostNextLevel`). Avec le nom `Bopl2_Contour` des versions
précédentes, l'index valait −1, envoyé comme 255.

**Noms affichés.** La grille demande le nom d'une capacité à `LocalizationTable.GetText(clé, langue)`, avec le nom
de l'entrée en minuscules (`contour`). La table du jeu n'a pas d'entrée pour Bopl². Le préfixe répond pour les
cinq clés de Bopl² seulement, sans tenir compte de la casse, et quelle que soit la langue, puisque ce sont des noms
propres. Le postfixe, exécuté en dernier, rétablit la réponse si un autre mod remplace `GetText` en entier
(comme BoplTranslator). Les noms suivent le style des étiquettes du jeu : en majuscules, convertis sans dépendre
de la culture du système. Les arguments sont pris par position (`__0`), parce que seuls les types de la méthode
sont certains. La règle est dans `RegistrationRules.LabelFor`, sans Unity, et testée unitairement. Le journal
note une fois le nom donné par Bopl² et, pour comparaison, celui que le jeu donne à Dash.

**Place dans la grille.** La grille de sélection place la case *i* (entrée *i*+1 de la liste) en colonne
*i* mod `columns` et en ligne *i* div `columns`. Elle n'a pas de place sous sa dernière ligne. Les cinq cases de
Bopl² ajoutent des lignes (deux de plus avec 3 colonnes). Le postfixe de mise en page garde le pas des colonnes
de la grille sans Bopl² et resserre les lignes pour que la dernière tombe où elle était
(`RegistrationRules.FitGrid`, `CompressedRowStep`). C'est la méthode de CrocAbilities et BindingChains sur la
2.5.1, qui font donc le même calcul. Les champs privés de la grille (`grid`, `rows`, `entrySize`) sont lus par
`AccessTools.FieldRefAccess`, jamais par injection `___champ` : avec HarmonyX 2.9, un patch dont le champ manque
reste enregistré et fait échouer tous les patchs suivants de la même méthode, y compris ceux des autres mods.
Le journal note une fois les rangées avec et sans Bopl², la taille des cases et la position du bas de la grille.

**Coordonnée le long d'une plateforme.** Le jeu repère un point du contour d'une plateforme
(`StickyRoundedRectangle.LocalPlayerPosFromPos` / `PositionFromLocalPlayerPos`) par une **fraction du tour** dans
[0, 1). La simulation parle en **abscisse curviligne** (unités du monde, dans [0, périmètre)), pour que vitesses,
largeurs et distances le long du contour ne dépendent pas de la taille de la plateforme. La conversion est faite à
un seul endroit, `SurfaceCoord` (simulation, utilisée par le pont et par le faux jeu des tests), et en flottants
dans `FxGeometry` pour la présentation. Une plateforme qui change de taille (rayons de croissance, animation de
niveau) garde chaque corps posé à sa fraction du contour : les points mémorisés sur un contour (cercles de Soleil,
fantômes de Fatum, point d'impact de Contour) font de même (`SurfaceCoord.Rescale`). Le domaine natif a été établi en lisant des plugins publiés qui
réimplémentent ou utilisent ces fonctions (MagicPen, VioletFlame, MapMaker, ConfigAll, BoplPossession, DarkMagic,
CrocAbilities) ; il reste à confirmer en jeu.

**Corps dans une forme de capacité native.** Pendant Dash, Roulade, Rocher, Foreuse, Météore, etc., le
`SlimeController` est désactivé et un objet de capacité bouge à sa place (`isInAbility`,
`GetActivePlayerCollision`). Le pont rapporte quand même ce corps, décrit par sa forme (position et vitesse de son
`PlayerBody`, sinon du `FixTransform` de la capacité active), avec `SlimeView.InAbility`, et seulement tant que
cette forme existe : un corps désactivé sans forme vivante (mort, en attente de résurrection) n'est pas vu. Les pouvoirs peuvent
donc le voir et le tuer (Soleil, Fatum, Verre), mais n'écrivent jamais sa vitesse : la forme appartient au jeu.
La position de la forme, la collision par laquelle le jeu la tue et la protection qui compte viennent toujours du
même objet (`FormRule`, règle sans Unity testée unitairement) : la collision active si elle a un corps à elle,
sinon l'objet de capacité et sa propre `PlayerCollision`. Une forme qu'aucune mort ne peut atteindre est rapportée
invulnérable : aucun pouvoir ne revendique ni ne retente alors une mort que le jeu refuserait.
Carambole est suspendue (sans perdre de charge) tant que son lanceur est dans une forme. Les écritures de cooldown
atteignent tout corps qui existe encore, même désactivé.

## 5. Multijoueur et déterminisme

Bopl Battle synchronise ses parties en *lockstep* : chaque pair exécute la même simulation à partir des mêmes
entrées. Bopl² s'insère dans ce modèle sans aucun message réseau à lui, en garantissant que sa simulation est une
fonction pure de l'état déjà synchronisé.

Règles appliquées (et vérifiées à la relecture) :
- **Arithmétique.** La simulation calcule en virgule fixe `F` (Q31.32), compatible bit à bit avec le `Fix` du jeu.
  Aucun flottant n'intervient dans une décision ; les conversions vers `float` n'existent que côté présentation.
- **Hasard.** Aucun pouvoir n'utilise le hasard ; `DetRandom` (graine fixe, xorshift) existe pour l'avenir. La
  présentation a son propre générateur (`FxRandom`) et ne touche jamais au générateur du jeu ni à celui de Unity.
- **Horloge.** Le temps simulé est la somme des `dt` reçus par `TickSimulation`, et `Effect.Age` n'avance pas
  pendant l'arrêt du temps natif. La durée du *tick* utilisée par une prédiction (`PowerWorld.TickDt`) est celle du
  *tick* en cours, notée à l'entrée du *tick* : jamais une valeur héritée d'un *tick* ou d'une partie précédente, si
  bien qu'un pair qui vient de lancer le jeu prédit exactement comme un pair qui joue depuis une heure. Ni
  `Time.time` ni l'horloge système ne sont lus.
- **Ordre.** Les effets avancent dans leur ordre de création ; les slimes sont énumérés dans l'ordre de la liste
  du jeu `Updater.updatables`, identique chez tous les pairs. Aucune itération de `Dictionary`/`HashSet` n'influence
  une décision.
- **Instantanés.** Les lectures de slimes sont mises en cache par *tick*. Elles ne peuvent être rafraîchies que
  pendant un *tick* du jeu (`PowerWorld.SimulationOpen`), si bien qu'un rendu à une autre fréquence ne peut pas
  changer ce que voit la simulation. Le pas de simulation relit toujours l'état de fin de *tick*, même si un
  lancement de pouvoir a déjà pris un instantané pendant que le jeu avançait encore ses objets.
- **Présentation isolée.** Les presenters ne consultent jamais les caches de la simulation. Ils ont leurs propres
  lectures, des tables reconstruites à chaque image (`FxGeometry`, `FxSlimes`). La recherche de plateforme de la
  simulation (`GameBridge.PlatformByHandle`) refait toujours un balayage complet en cas d'absence : son résultat
  ne dépend pas de qui l'a appelée avant.
- **Préférences locales.** `Bopl2Config` ne contient que des réglages de présentation (volume, densité de
  particules, tremblement, flashs, outils de développement). Aucune valeur de gameplay n'est configurable : deux
  joueurs aux réglages différents restent synchronisés, et personne ne peut modifier les règles pour soi.
- **Morts.** Les pouvoirs tuent par le chemin de mort natif du jeu (`GameBridge.Kill`), qui respecte
  l'invulnérabilité, les résurrections et le décompte des points. Un corps invulnérable au moment du glas de Fatum
  n'est pas frappé (il compte comme échappé), et pour Soleil son cercle le suit tant qu'il est protégé.
- **Clones et morts du lanceur.** Un effet référence des *handles* (`HierarchyNumber`) et les résout à chaque
  *tick*. Un effet dont le lanceur a disparu se termine (`Cancelled`) ; pour Carambole le cooldown démarre alors
  quand même, si bien qu'un corps ressuscité ne récupère jamais une bille gratuite. Une cible de Fatum absente un
  instant reste marquée : seule sa présence au glas compte. Une plateforme détruite termine un Verre et coupe une
  onde de Contour.
- **Manches.** `Updater.PreLevelLoad` appelle `SimHost.ResetRound` : tous les effets se terminent avec la
  raison `Reset`, les caches du pont sont vidés, les particules, anneaux, boucles sonores et maillages sont
  effacés. Aucun objet temporaire ne survit à une manche.
- **Erreurs.** Une exception dans un *tick* est journalisée (cinq fois au plus) puis le monde est réinitialisé.
  Le jeu continue. Comme le code est déterministe, l'exception se produit chez tous les pairs au même *tick*.

Limite connue : tous les joueurs d'une partie en ligne doivent avoir la même version de Bopl² (comme pour tout mod
qui ajoute des capacités).

## 6. Présentation : VFX et audio

- **Rendu.** `FxBatch` rassemble tous les quads de la frame dans deux maillages dynamiques (couche « arrière » et
  couche « avant »), avec un atlas unique généré par `tools/assetgen/fxgen.py`. Les tampons sont alloués une fois :
  rien n'est alloué par frame. Au-delà du plafond (3072 quads par couche), les quads en trop sont ignorés.
- **Particules.** Le pool est fixe (1536 particules) et, quand il est plein, les plus anciennes sont remplacées. Le
  pool d'anneaux exacts (`FxRings`) compte 96 entrées. L'option `EffectsIntensity` réduit le nombre de particules,
  jamais les indices de règle (fantômes, anneaux, cercles de craie, voile de verre, fissures).
- **Hit-pause.** Elle est purement visuelle : les particules se figent quelques images, la simulation jamais.
- **Audio.** `Sfx` décode les WAV embarqués et gère la polyphonie par son, l'intervalle minimal de
  redéclenchement, la priorité, le panoramique selon la position dans le monde, et des boucles par effet (clés
  construites une seule fois). Le mixage de chaque son est dans `Audio/SoundTable.cs`.
- **Accessibilité.** Le tremblement d'écran est désactivable. `ReducedFlashes` plafonne l'opacité des éclairs.
  Aucun flash plein écran n'est utilisé.

## 7. Sécurité et transparence

- Aucune connexion réseau : le mod n'utilise aucune API réseau (pas de `WebClient`, `HttpClient`,
  `UnityWebRequest` ni socket).
- Aucune télémétrie, aucune collecte de données. Le journal BepInEx ne reçoit que des messages techniques (hooks
  installés, étapes de l'enregistrement des pouvoirs, erreurs).
- Aucun code chargé dynamiquement (pas d'`Assembly.Load`, pas de `Process.Start`). Le mod est une seule DLL, dont
  la source est entièrement dans ce dépôt.
- Aucune commande cachée et aucun privilège lié à un compte. Les outils de développement (`Dev/DevTools.cs`) sont
  désactivés par défaut, **toujours inactifs en ligne et en replay**, et en lecture seule : ils montrent les zones
  exactes des effets (F8) et écrivent une ligne de statistiques dans le journal (F9). Ils ne peuvent ni lancer, ni
  faire apparaître, ni tuer, ni modifier quoi que ce soit.
- Les assets sont tous générés par le code de `tools/assetgen` (aucune ressource tierce). Licence : MIT
  (`LICENSE`).
- Le build ne télécharge que des paquets NuGet : les assemblies de référence de Unity et de BepInEx (avec leurs
  dépendances : HarmonyX, MonoMod, Mono.Cecil…) et la pile de test (xUnit, Microsoft.NET.Test.Sdk et leurs
  dépendances). `NuGet.config`
  efface toute source configurée sur la machine (`<clear/>`) et associe chaque paquet à une seule source
  (`packageSourceMapping` : BepInEx et Unity depuis le flux BepInEx, tout le reste depuis nuget.org). Les fichiers
  `packages.lock.json` versionnés figent chaque paquet, dépendances transitives comprises, par version et par
  empreinte de contenu ; `build.sh` restaure en mode verrouillé. La compilation du plugin n'importe aucune logique
  de build venue d'un paquet (`IncludeAssets="compile"` ; l'ancien `BepInEx.PluginInfoProps`, inutilisé, a été
  retiré). L'étape de tests, elle, exécute le code des paquets de test figés par les fichiers de verrouillage
  (cibles MSBuild de xUnit et du Test SDK, analyseurs xUnit, hôte de test).
- La DLL publiée ne contient aucun chemin de la machine de build : en Release, les chemins des sources du PDB
  embarqué sont remplacés par `/_/` (`PathMap` explicite et `ContinuousIntegrationBuild`, dans
  `Directory.Build.props`, sans dépendre de git). Aucun enregistrement SourceLink n'y est embarqué : il porterait
  l'URL du dépôt d'origine du clone, si bien que deux clones du même commit donneraient des DLL différentes.

## 8. Build reproductible

```bash
./build.sh
```

Étapes :
1. Refuse de construire depuis un arbre de travail modifié (sauf `ALLOW_DIRTY=1` pour un build de développement,
   marqué `-dirty`) : le paquet correspond toujours à un commit précis.
2. Génère les assets : textures FX, icônes 512×512 et icône Thunderstore 256×256, sons WAV 16 bits mono 44,1 kHz.
   Les générateurs utilisent des graines fixes, et le script vérifie que la sortie est identique, bit à bit, aux
   assets versionnés.
3. Restaure les paquets en mode verrouillé, lance les tests de la simulation.
4. Compile le plugin, contre les stubs ou contre le jeu (`BOPL_GAME_DIR`).
5. Assemble `dist/stage` puis produit `dist/Bopl2-1.0.2.zip` avec `tools/package.py`, qui écrit un ZIP
   déterministe (entrées triées, horodatages fixes). Le `README.md` du paquet reçoit des liens absolus vers le
   dépôt, figés sur le commit du build, pour qu'ils fonctionnent sur la page Thunderstore.

Contenu du ZIP (format Thunderstore) :
```
manifest.json  icon.png  README.md  CHANGELOG.md
plugins/Bopl2/Bopl2.dll  plugins/Bopl2/LICENSE.txt  plugins/Bopl2/BUILDINFO.txt
```
`BUILDINFO.txt` donne le commit exact des sources, ce contre quoi le plugin a été compilé (stubs ou jeu) et la
version du SDK.

**Installation manuelle.** Dans Thunderstore Mod Manager ou r2modman : *Settings → Import local mod*, puis choisir
le ZIP. Sans gestionnaire : installer BepInExPack 5.4.2305, puis copier `plugins/Bopl2/` dans
`Bopl Battle/BepInEx/plugins/`.

## 9. Tests : ce qui a été vérifié, et comment

Il faut distinguer trois niveaux de vérification :

| Niveau | Statut | Détail |
|---|---|---|
| Tests unitaires de la simulation | **exécutés, tous verts** | `tests/Bopl2.Simulation.Tests` : le vrai code des pouvoirs contre un faux jeu qui reproduit la gravité et la traînée natives, l'atterrissage et les plateformes. Ces tests couvrent le fonctionnement normal, les cas limites (morts, invulnérabilité, plateformes mobiles, corps qui apparaissent), les interactions entre pouvoirs (par exemple le regard de Soleil qui suspend Fatum) et le déterminisme (deux mondes identiques donnent des événements identiques). `RegressionTests.cs` contient un test de non-régression par correction de la 1.0.1 ; chacun échoue si l'on retire sa correction (vérifié en annulant chaque correction une à une). La règle de forme du pont (`src/Bopl2/Bridge/FormRule.cs`, sans Unity) est compilée dans le projet de tests et testée de la même façon, comme les règles de choix de la liste des capacités (`RegistrationRules`, `RegistrationTests.cs`, 1.0.2) ; `RegistrationTests.cs` vérifie aussi, par lecture du source (vérification statique), que `Plugin` ne retire jamais ses hooks et que le travail par image tourne sur le `Runner` caché. Il vérifie également que le stub déclare les trois membres d'`IPlayerIdHolder` et que `PowerAbility` implémente chaque membre des interfaces du jeu qu'elle déclare. Il teste enfin le contrôle de chargement des composants : liste des membres manquants sur une classe de base émise à l'exécution sans un membre d'interface, et décision du contrôle quand le runtime refuse un composant (refus simulé : sous CoreCLR, une classe incomplète ne peut pas être obtenue). Il teste aussi les noms affichés (casse de la clé, autres clés laissées au jeu, indépendance de la culture), le calcul des rangées de la grille avec et sans Bopl² et le nom des objets modèles ; l'installation des deux hooks de menu n'est vérifiée que par lecture du source. Le reste du pont ne peut s'exécuter que dans le jeu. |
| Chargement des composants hors du jeu | **exécuté** | à la main, contre le stub (pas contre le jeu). Avec Mono 6.8 et CoreCLR, le `Bopl2.dll` de la 1.0.1 échoue sur les cinq pouvoirs quand `IPlayerIdHolder` a trois membres (Mono : `no implementation for interface method IPlayerIdHolder::GetPlayerMaterial()`), et celui de la 1.0.2 les charge. Avec Mono seulement, le contrôle de la 1.0.2, sur une variante compilée sans la méthode, nomme le membre manquant : CoreCLR refuse la classe dès qu'on la nomme. |
| Compilation du plugin | **exécutée** | contre les stubs de signatures du jeu, ce qui valide les noms et les signatures de l'API utilisée, pas son comportement |
| Relecture statique | **exécutée** | relectures adversariales du déterminisme, des cas limites, de l'intégration et de la sécurité |
| Tests en jeu | **NON exécutés** | l'environnement de développement de cette version n'avait pas accès au jeu. Rien n'a été lancé dans Bopl Battle, ni en local ni en ligne. |

Ce que seuls des tests en jeu pourront confirmer :
- l'installation effective des hooks sur la version publique actuelle du jeu, et la survie du `Runner` caché ;
- le chargement des composants de pouvoir contre le vrai `Assembly-CSharp` (vérifié seulement contre le stub) ;
- la présence des pouvoirs dans les menus et le bon cercle de cooldown ;
- le rendu (couches de tri des maillages, échelle des effets à l'écran) et le mixage réel des sons ;
- la décroissance native de la vitesse externe et du contrôle en l'air après une projection (non modélisée par le
  faux jeu) ;
- les interactions avec les objets natifs qui ne sont pas de la classe `Item` (Carambole ne choque que les objets
  de cette classe) ;
- la synchronisation en ligne réelle entre deux machines.

**Liste de contrôle avant publication**, à dérouler dans le jeu :
1. Compiler contre le jeu (`BOPL_GAME_DIR`) et vérifier le journal : « Bopl² 1.0.2 loaded: 5 powers, 8 hooks;
   power components load. » (huit classes de patch, composants chargeables). Après la sélection des personnages,
   vérifier « Bopl²: added 5 powers to the ability list » et « Bopl² registration: AbilityGrid.Awake reads
   'AbilityIcons' … the list the powers were added to ». Vérifier ensuite que les cinq pouvoirs sont sélectionnables :
   sans le jeu complet, le jeu verrouille probablement les entrées situées au-delà de sa liste gratuite, ce que la
   ligne « added » ne montre pas. Vérifier le nom sous chaque icône (lignes « Bopl² names: … » du journal) et la
   grille (ligne « Bopl² grid: … ») : les deux lignes ajoutées restent dans le panneau, et la navigation au clavier
   et à la manette atteint chaque case, y compris depuis la dernière ligne incomplète. En ligne, vérifier que
   l'adversaire reçoit bien le pouvoir choisi par l'hôte.
2. Vérifier la coordonnée de contour : lancer Contour sur une petite et une grande plateforme ; les deux fronts
   doivent suivre le bord, se rejoindre à l'opposé du point d'impact et soulever les slimes qu'ils croisent.
3. Vérifier les formes natives : Dash pendant Carambole (la bille reste active, sans frapper), Soleil sur un joueur
   en Roulade, Dash qui finit sur du Verre.
4. En local à deux joueurs, pour chaque pouvoir : un cas normal, un raté, une mort, une utilisation pendant
   l'arrêt du temps, un clone et une fin de manche.
5. Utiliser les cinq pouvoirs ensemble, avec l'overlay F8 activé, et surveiller les images par seconde.
6. Jouer une partie en ligne entre deux machines avec les cinq pouvoirs, puis comparer les journaux.
