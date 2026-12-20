# Bopl²

**Cinq nouveaux pouvoirs pour Bopl Battle, entièrement originaux, avec leurs propres icônes, effets et sons.**
*Five new, fully original abilities for Bopl Battle, with their own icons, effects and sounds.* — [English below](#english)

Version 1.0.2 · BepInEx 5 · compatible avec le jeu en ligne (tous les joueurs doivent avoir Bopl²) · licence MIT

---

## Français

### Les pouvoirs

| Pouvoir | En une phrase |
|---|---|
| **Contour** | Frappez votre plateforme : deux ondes vertes en font le tour, bords et dessous compris. Elles projettent tout ce qu'elles touchent, puis jaillissent en geyser là où elles se rejoignent. |
| **Fatum** | Un gong marque les ennemis proches et place un fantôme là où chacun *sera* dans 1,2 s s'il ne change rien. Au glas, ceux qui sont sur leur fantôme sont frappés. Changez de trajectoire pour y échapper. |
| **Soleil !** | « Un… deux… trois… » : l'Œil s'ouvre au-dessus de l'arène et trace un cercle de craie sous **chaque** slime, vous compris. Pendant 1,2 s, sortir de son cercle, c'est être pris. |
| **Carambole** | Pendant 4 s, vous devenez une bille de billard : trois chocs élastiques qui transmettent votre élan à ceux que vous percutez. |
| **Verre** | Changez une plateforme en verre pour 6 s. Une chute normale ne la casse jamais. Un impact trop rapide (projeté, lancé, percuté) fait éclater le slime. |

Les pouvoirs se combinent : le regard de Soleil ! fige le compte à rebours de Fatum, une Carambole peut envoyer un
ennemi sur un Verre assez vite pour le briser, une onde de Contour peut faire sortir quelqu'un de son cercle de
craie… La matrice complète est dans [`docs/SYNERGY_MATRIX.md`](docs/SYNERGY_MATRIX.md).

### Installation

- **Thunderstore Mod Manager / r2modman** : installez *Bopl2*. Pour une version locale : *Settings → Import local
  mod*, puis choisissez `Bopl2-1.0.2.zip`.
- **Manuellement** : installez BepInExPack 5.4.2305, puis copiez le dossier `plugins/Bopl2/` du ZIP dans
  `Bopl Battle/BepInEx/plugins/`.

Les cinq pouvoirs apparaissent ensuite dans la sélection des capacités, au même titre que les pouvoirs natifs.

Pour vérifier l'installation, ouvrez `BepInEx/LogOutput.log` :
- au démarrage : `Bopl² 1.0.2 loaded: 5 powers, 8 hooks; power components load.` Si le jeu ne peut pas charger
  un composant de pouvoir (après une mise à jour du jeu, par exemple), une erreur nomme le membre en cause et
  Bopl² reste désactivé ;
- après la sélection des personnages : `Bopl²: added 5 powers to the ability list 'AbilityIcons'`, suivi des index
  des cinq pouvoirs. Chaque étape de l'enregistrement y est notée une fois (lignes `Bopl² registration: …`).
  Les lignes `Bopl² grid: …` et `Bopl² names: …` décrivent la mise en page de la grille et les noms affichés.

Bopl² ne dépend pas du réglage `HideManagerGameObject` de `BepInEx.cfg`. Le jeu complet est probablement nécessaire :
le jeu verrouille les entrées situées au-delà de sa liste gratuite, et les pouvoirs de Bopl² viennent après les
capacités natives. Bopl² ne lit pas si vous possédez le jeu complet.

### Réglages (`BepInEx/config/com.bopl2.powers.cfg`)

Ces réglages sont purement locaux et ne changent jamais les règles du jeu : deux joueurs aux réglages différents
restent synchronisés.

| Réglage | Défaut | Effet |
|---|---|---|
| `Audio / MasterVolume` | 0.8 | volume des sons de Bopl² |
| `Visuals / EffectsIntensity` | 1 | densité des particules (0,25–1). Les indices de règle restent toujours visibles. |
| `Visuals / ScreenShake` | true | tremblement de caméra |
| `Visuals / ReducedFlashes` | false | éclairs atténués (photosensibilité) |
| `Developer / EnableDevTools` | false | overlay de test local en lecture seule (F8 : zones exactes, F9 : statistiques). Toujours inactif en ligne. |

### Transparence

Bopl² n'établit aucune connexion réseau. Il ne fait aucune télémétrie, ne collecte aucune donnée, ne charge aucun
code distant, n'a aucune commande cachée et n'accorde aucun privilège lié à un compte. Tout le code source est
dans ce dépôt, et tous les assets (icônes, textures, sons) sont générés par les scripts de `tools/assetgen`.

### Pour les développeurs

```bash
./build.sh
```

Ce script génère les assets, lance les tests et compile le plugin, puis produit `dist/Bopl2-1.0.2.zip` (voir
[`docs/TECHNICAL.md`](docs/TECHNICAL.md)). Il faut un clone git du dépôt (pas une archive des sources), git, le .NET SDK 8+ et Python 3 avec numpy et
pillow.

Documentation : [game design](docs/GAME_DESIGN.md) · [synergies](docs/SYNERGY_MATRIX.md) ·
[direction artistique et sonore](docs/design/02_art_and_audio.md) · [analyse des pouvoirs natifs](docs/design/01_native_analysis.md)
· [technique](docs/TECHNICAL.md) · [changelog](CHANGELOG.md)

**État des tests :** la simulation des cinq pouvoirs est couverte par des tests unitaires, tous verts, et le plugin
compile contre les signatures de l'API du jeu. **Cette version n'a pas encore été testée dans le jeu lui-même.** La
liste de contrôle à dérouler en jeu est dans `docs/TECHNICAL.md`, section 9.

---

## English

### The powers

- **Contour**: slam your platform. Two green waves race around its whole outline (edges and underside included),
  fling whatever they meet, and erupt in a geyser where they meet.
- **Fatum**: a gong marks nearby enemies and puts a ghost where each of them *will be* in 1.2 s if nothing changes.
  When the bell tolls, whoever is still on their ghost is struck. Change your course to escape.
- **Soleil!**: "one… two… three…". The Eye opens above the arena and draws a chalk circle under **every** slime,
  including you. For 1.2 s, leaving your circle gets you caught.
- **Carambole**: for 4 s you are a cue ball. You get three elastic collisions that pass your momentum on to
  whoever you hit.
- **Verre** (glass): turn a platform into glass for 6 s. A normal fall never breaks it, but a slime that lands too
  fast (launched, thrown, rammed) shatters.

### Install

- **Thunderstore Mod Manager / r2modman**: install *Bopl2*. For a local build, use *Settings → Import local mod*
  and choose `Bopl2-1.0.2.zip`.
- **Manual**: install BepInExPack 5.4.2305, then copy `plugins/Bopl2/` from the ZIP into
  `Bopl Battle/BepInEx/plugins/`.

All players of an online match need the same version of Bopl².

To check the install, open `BepInEx/LogOutput.log`:
- at start-up: `Bopl² 1.0.2 loaded: 5 powers, 8 hooks; power components load.` If the game cannot load a power
  component (after a game update, say), an error names the member at fault and Bopl² stays disabled;
- after visiting character select: `Bopl²: added 5 powers to the ability list 'AbilityIcons'` followed by the five
  powers' indices. Every registration step is logged once (`Bopl² registration: …` lines). The
  `Bopl² grid: …` and `Bopl² names: …` lines describe the grid layout and the names shown.

Bopl² does not depend on `HideManagerGameObject` in `BepInEx.cfg`. The full game is probably required: the game
locks entries past its free list, and Bopl²'s powers come after the native abilities. Bopl² does not read whether
you own the full game.

### Settings

The settings in `BepInEx/config/com.bopl2.powers.cfg` are local presentation preferences only: volume, particle
density, screen shake, reduced flashes and local read-only dev tools, which are always off online. Gameplay values
are compile-time constants, so they are identical for everyone.

### Transparency

The mod makes no network connections. It has no telemetry, collects no data, loads no remote code, has no hidden
commands and grants no account-based privileges. The full source is in this repository, and every asset is
generated by the scripts in `tools/assetgen`.

### Build and test status

Run `./build.sh` from a git clone of the repository (git, .NET SDK 8+, Python 3 with numpy and pillow). The simulation of the five powers is covered by
unit tests, which all pass, and the plugin compiles against the game's API signatures. **This version has not yet
been tested inside the game itself.** See `docs/TECHNICAL.md` §9 for the in-game checklist.

License: MIT.
