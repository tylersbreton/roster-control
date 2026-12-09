# Nouveautés

Les notes des versions récentes en français. Les versions absentes d'ici s'affichent en anglais (CHANGELOG.md).

## 1.17.0

- **Vos parties** — ajoutez votre Riot ID et votre région dans *Paramètres → Compte Riot* (ni mot de passe ni connexion Riot) et la nouvelle page **Historique des parties** liste vos parties récentes en classée solo/duo, classée flexible, draft normale et ARAM : le résultat, votre champion, KDA, CS, objets, runes et adversaire de voie, avec le tableau des scores complet en un clic. Un résumé affiche votre bilan, votre KDA moyen et vos champions les plus joués, et vous pouvez filtrer par file, rôle et champion. Les parties s'actualisent au lancement de l'application, quand vous appuyez sur *Actualiser* et, sous Windows, quelques minutes après la fin d'une partie si l'intégration au client League est activée.
- **Votre propre bilan partout** — la page d'un champion affiche séparément vos parties sur la Faille de l'invocateur et en ARAM, les cartes du roster indiquent combien de parties vous avez jouées avec chaque champion dans ce rôle, et Affrontements, Contres et Draft affichent votre bilan contre les ennemis. Rosters suggère des champions que vous jouez ou que vous maîtrisez bien et qui ne sont pas encore dans le roster. Les parties en ARAM ne comptent jamais dans vos statistiques de la Faille de l'invocateur.
- **Chronologie des parties** — ouvrir une partie dans l'Historique des parties charge sa chronologie (seulement à ce moment-là, et une fois) : votre CS et votre or face à votre adversaire de voie à 10 et 15 minutes, votre avance en or minute par minute, votre ordre des compétences et vos objets dans l'ordre où vous les avez achetés.
- **Rang** — une nouvelle page dans *Mon historique* affiche votre rang actuel et trace vos PL au fil du temps. Riot ne donne que votre rang actuel : l'historique commence quand vous connectez votre compte ; les promotions et rétrogradations apparaissent aussi dans les Notifications. Un changement de PL qui couvre plusieurs parties jouées pendant que l'application était fermée le signale (« +48 PL · sur 3 parties »). Chacune de ces parties en reçoit une part estimée d'après vos gains et pertes habituels, marquée d'un *, pour que le graphique et l'Historique des parties montrent toujours les PL partie par partie. Vos gains et pertes habituels sont la médiane de vos propres changements d'une seule partie, sans les victoires doublées ni les défaites gratuites. Un changement qui ne leur correspond pas est signalé avec ce qui peut le causer (protection du remplissage automatique, un coéquipier qui quitte la partie, une esquive, une perte par inactivité), car Riot n'indique pas quelles parties étaient protégées. Une rétrogradation de palier (Riot vous place alors à 25, 50 ou 75 PL), la perte par inactivité et une nouvelle saison sont indiquées comme telles.
- **Les sauvegardes gardent votre historique** — avec un compte Riot lié, les sauvegardes (fichiers, celles de chaque jour et celles envoyées par code) contiennent aussi le compte avec son historique de PL et ses objectifs. Riot ne donne que votre rang actuel : l'historique ne pourrait pas être récupéré sur un autre PC ou sur l'iPhone. Restaurer une sauvegarde les remplace sur l'appareil.
- **Notifications** — la cloche de la barre de titre conserve sur votre appareil les résumés de parties (« Victoire avec Ahri, 8/2/10, votre 4e victoire contre Zed. 3 victoires d'affilée. »), les changements de rang, un nouveau patch, une mise à jour de l'application et les actualisations Riot qui ont échoué. Après une absence, les parties les plus récentes ont chacune un résumé et les autres une seule ligne. Cliquez sur l'une d'elles pour l'ouvrir.
- **La barre latérale en groupes** — *Préparation* (Rosters, Contres, Draft, Choix aléatoire), *Mon historique* (Historique des parties, Rang) et *Bibliothèque* (Champions, Objets, Runes, Statistiques des champions) ; le menu Plus sur iPhone suit les mêmes groupes.
- **Tendances** — une nouvelle page dans *Mon historique* : votre forme (taux de victoire sur vos 20 dernières parties, et parties par semaine), vos champions (bilan, KDA, CS par minute), quand vous jouez (par jour de la semaine, moment de la journée et partie de la session), et vos rôles et adversaires de voie, chaque graphique avec ce qu'il faut en retenir en une ligne. Une liste Joué avec montre les joueurs de votre équipe dans deux parties ou plus et votre bilan ensemble ; cliquez sur l'un d'eux pour ces parties.
- **Objectifs** — fixez-vous un rang à atteindre (avec les parties qu'il reste à votre taux de victoire récent), une statistique ou un taux de victoire sur vos dernières parties (pour un champion, un rôle ou une file si vous voulez), ou une habitude de jeu (au plus tant de parties par jour, ou s'arrêter après tant de défaites). La progression et un graphique sur la page Rang, un résumé dans Tendances, et un rappel quand une habitude dérape.
- **Calendrier et vos propres builds** — l'Historique des parties affiche un calendrier des jours où vous avez joué, en vert les jours gagnants et en rouge les jours perdants ; cliquez sur un jour pour voir ses parties. L'onglet Builds d'un champion liste ce que vous avez vraiment construit dans vos parties, avec votre bilan, et *Enregistrer comme build* en garde un.
- **Confidentialité** — vos parties viennent de Riot via le serveur de Roster Control, qui conserve chaque partie qu'il récupère (les Riot ID des joueurs, les champions et les résultats) pour ne la récupérer qu'une fois, et n'enregistre jamais qui l'a demandée. Retirer le compte dans les Paramètres supprime les parties enregistrées sur votre appareil. Le site a désormais des conditions d'utilisation, et la politique de confidentialité couvre les Riot ID. Un joueur peut demander que son Riot ID soit retiré des parties du serveur : il est remplacé par « Retiré à sa demande ».
- Les champions dont Riot ne publie pas l'illustration large, comme Fiddlesticks, affichent désormais leur illustration normale sur la page du champion et dans Choix aléatoire au lieu d'un espace vide.

## 1.16.0

- **La Draft suit le client League (Windows)** — activez *Paramètres → Intégration au client League* (désactivée tant que vous ne l'activez pas ; l'application pose la question une fois) et la page Draft se remplit seule avec votre sélection des champions : choix, bannissements, rôles de votre équipe, champions survolés par vos coéquipiers (en transparence), et échanges d'ordre de choix, de rôle et de champion. Quand une sélection des champions commence, la page Draft demande s'il faut la suivre ; sur les autres pages, un avis propose de l'ouvrir. Cliquez sur un coéquipier pour voir les meilleurs choix pour son rôle parmi tous les champions, et sur vous pour revenir à votre pool. Seules les drafts de la Faille de l'invocateur comptent (classées, normale en draft, Clash) ; l'ARAM et les autres modes sont ignorés. Il ne fait que lire : Roster Control ne clique ni ne change jamais rien dans le client, et rien ne quitte votre PC.

## 1.15.1

- **Roster Control sur iPhone et iPad** — l'application est maintenant sur l'App Store, gratuite (iOS 15 ou ultérieur). Pour y transférer votre roster, envoyez-le avec un code de partage (*Partager…* dans le menu du roster) et scannez son QR code avec l'appareil photo de l'iPhone, ou envoyez toutes vos données avec *Paramètres → Sauvegarde et restauration → Envoyer avec un code…*. Sur iPhone et iPad, les pourboires de *Paramètres → Soutenir le développement* sont désormais disponibles.

## 1.15.0

- **Pourboires sur iPhone et iPad** — *Paramètres → Soutenir le développement* propose désormais un petit, moyen ou gros pourboire via l'App Store. Les pourboires ne débloquent rien : tout reste gratuit. Sous Windows, le bouton ouvre toujours GitHub Sponsors.

## 1.14.1

- **Téléphones et tablettes** — les textes qui dépassaient du bord droit de l'écran passent désormais à la ligne (l'alerte sur les dégâts de la Draft, les parties et l'évolution de l'onglet Méta, la note OP.GG des Contres et la ligne de soutien dans les Paramètres), et la priorité d'une carte du roster est abrégée au lieu de passer sous son taux de victoire. Retirer un ban ou un adversaire ne cache plus le champion derrière un grand bouton ×, les dates du graphique Méta ne se chevauchent plus en chinois, japonais et coréen, et ouvrir un champion sur son onglet Méta fait défiler les onglets jusqu'à lui.
- **Langues** — les groupes par rôle d'un nouveau roster (Top, Jungle, etc.) sont nommés dans la langue de l'application, et les libellés *attendu* et *global* de la Draft sont traduits.

## 1.14.0

- **Langues** — Roster Control parle désormais anglais (États-Unis et Royaume-Uni), espagnol (Espagne et Amérique latine), portugais du Brésil, français, coréen, chinois simplifié et traditionnel, et japonais. L'application démarre dans la langue de votre appareil (en anglais si ce n'en est pas une de celles-ci) ; changez-la dans *Paramètres → Affichage → Langue*. Les noms et descriptions des champions, objets, runes et compétences arrivent dans la même langue grâce aux traductions officielles de Riot, et la recherche par noms et surnoms anglais fonctionne toujours.
- **Envoyer un retour** — *Envoyer un retour…*, en bas des Paramètres, signale un bug ou propose une idée. Il devient un ticket sur la page GitHub du projet, que vous pouvez suivre, avec la version de l'application et l'appareil joints. Vous pouvez ajouter le journal récent de l'application (votre nom et vos dossiers en sont retirés) et une adresse e-mail pour une réponse, qui reste privée et n'apparaît jamais sur GitHub.

## 1.13.0

- **Partager avec un code** — *Partager…* dans le menu du roster propose maintenant **Obtenir un code** : un code comme `K7QM-4XPA` (et un QR code) qu'un ami, ou vous sur un autre ordinateur, saisit avec *Saisir un code de partage…* dans le menu du roster pour ajouter le roster. Un code fonctionne une seule fois, pendant 30 minutes. Son contenu est chiffré sur votre ordinateur avec le code comme clé : le serveur ne voit jamais le code ni rien qu'il puisse lire. Le partage par fichier fonctionne toujours comme avant.
- **Tout transférer sur un autre appareil** — *Paramètres → Sauvegarde et restauration → Envoyer avec un code…* envoie toutes vos données de la même façon. Saisir le code sur l'autre appareil demande confirmation avant de remplacer ses données, et enregistre d'abord une sauvegarde de sécurité.

## 1.12.2

- **Ajouter des champions à un groupe** — cliquer sur un champion déjà dans le groupe le retire, pour corriger un mauvais clic dans le sélecteur. Les champions déjà dans le groupe sont mis en évidence.
- Le menu contextuel d'une carte du roster affiche une coche à côté de sa priorité actuelle.

## 1.12.1

- La variation sous le taux de victoire de l'onglet Méta affiche les centièmes de point, comme le graphique : une hausse de 0,03 point n'affiche plus « Aucun changement ».

## 1.12.0

- **Fenêtres étroites** — la fenêtre peut maintenant descendre jusqu'à 420 × 520, pour se placer à côté du jeu ou dans un coin de l'écran. Les pages se réorganisent : sous 1100 pixels de large, la barre latérale devient une rangée d'icônes, et sous 600, les onglets passent en bas, les colonnes s'empilent et les panneaux latéraux s'ouvrent depuis le bas de la fenêtre.
- **Le graphique de l'onglet Méta zoome** — les taux de victoire bougent généralement de quelques dixièmes de point, alors le graphique s'adapte maintenant à l'ampleur du changement et le mouvement devient visible. Un taux qui n'a pas bougé garde l'échelle large avec la ligne des 50 %.
- **Variation sur tout le graphique** — la variation sous le taux de victoire part maintenant du premier jour affiché (jusqu'à 30 jours), et non plus d'hier. Elle indique « Aucun changement » quand elle s'arrondit à zéro, et les baisses sont en rouge (elles étaient en vert).
- La première date du graphique ne chevauche plus le pourcentage du bas.
- **Choix aléatoire** tire parmi tous les champions quand aucun de vos groupes n'a encore de champions, et revient à vos groupes dès que vous en ajoutez.
