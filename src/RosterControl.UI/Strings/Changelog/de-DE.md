# Neuigkeiten

Die Hinweise zu den letzten Versionen auf Deutsch. Versionen, die hier fehlen, werden auf Englisch angezeigt (CHANGELOG.md).

## 1.16.0

- **Draft folgt dem League-Client (Windows)** – schalte *Einstellungen → League-Client-Integration* ein (sie ist aus, bis du das tust; die App fragt einmal), und die Draft-Seite füllt sich aus deiner Championauswahl selbst aus: Picks, Banns, die Rollen deines Teams, die Champions, die deine Mitspieler gerade anzeigen (verblasst), sowie Tausche von Pick-Reihenfolge, Rollen und Champions. Wenn eine Championauswahl beginnt, fragt die Draft-Seite, ob sie ihr folgen soll; auf anderen Seiten bietet ein Hinweis an, sie zu öffnen. Klicke auf einen Mitspieler, um die besten Picks für seine Rolle aus allen Champions zu sehen, und auf dich selbst, um zu deinem Pool zurückzukehren. Nur Drafts auf der Kluft der Beschwörer zählen (Rangliste, normaler Draft, Clash); ARAM und andere Modi bleiben unberührt. Es wird nur gelesen: Roster Control klickt nie etwas an und ändert nichts im Client, und nichts verlässt deinen PC.

## 1.15.1

- **Roster Control auf iPhone und iPad** – die App ist jetzt kostenlos im App Store (iOS 15 oder neuer). Um deinen Kader zu übertragen, sende ihn mit einem Freigabecode (*Teilen…* im Kadermenü) und scanne seinen QR-Code mit der Kamera deines iPhones, oder sende alle deine Daten mit *Einstellungen → Sichern → Mit einem Code senden…*. Auf iPhone und iPad sind die Trinkgelder unter *Einstellungen → Entwicklung unterstützen* jetzt verfügbar.

## 1.15.0

- **Trinkgelder auf iPhone und iPad** – *Einstellungen → Entwicklung unterstützen* bietet jetzt ein kleines, mittleres oder großes Trinkgeld über den App Store an. Trinkgelder schalten nichts frei: Alles bleibt kostenlos. Unter Windows öffnet es weiterhin GitHub Sponsors.

## 1.14.1

- **Telefone und Tablets** – Text, der über den rechten Bildschirmrand hinauslief, wird jetzt umgebrochen (die Schadenswarnung im Draft, Spiele und Änderung im Meta-Tab, der OP.GG-Hinweis in den Konterpicks und die Sponsoren-Zeile in den Einstellungen), und die Priorität einer Kaderkarte wird gekürzt, statt unter ihre Siegrate zu laufen. Das Entfernen eines Banns oder Gegners verdeckt den Champion nicht mehr hinter einer großen ×-Schaltfläche, die Datumsangaben im Meta-Diagramm überlappen sich auf Chinesisch, Japanisch und Koreanisch nicht mehr, und das Öffnen eines Champions auf seinem Meta-Tab scrollt die Tabs dorthin.
- **Sprachen** – die Rollengruppen eines neuen Kaders (Oben, Dschungel usw.) werden in der Sprache der App benannt, und die Beschriftungen *erwartet* und *insgesamt* im Draft sind übersetzt.

## 1.14.0

- **Sprachen** – Roster Control spricht jetzt Englisch (USA und Großbritannien), Spanisch (Spanien und Lateinamerika), brasilianisches Portugiesisch, Französisch, Koreanisch, vereinfachtes und traditionelles Chinesisch sowie Japanisch. Es startet in der Sprache deines Geräts (Englisch, wenn es keine davon ist); ändere sie unter *Einstellungen → Anzeige → Sprache*. Namen und Beschreibungen von Champions, Gegenständen, Runen und Fähigkeiten kommen in derselben Sprache aus Riots eigenen Übersetzungen, und die Suche nach englischen Namen und Spitznamen funktioniert weiterhin.
- **Feedback senden** – *Feedback senden…* unten in den Einstellungen meldet einen Fehler oder schlägt eine Idee vor. Daraus wird ein Issue auf der GitHub-Seite des Projekts, das du verfolgen kannst, mit angehängter App-Version und Geräteangabe. Du kannst das aktuelle Protokoll der App (dein Name und deine Ordner werden entfernt) und eine E-Mail-Adresse für eine Antwort hinzufügen, die privat bleibt und nie auf GitHub angezeigt wird.

## 1.13.0

- **Mit einem Code teilen** – *Teilen…* im Kadermenü hat jetzt **Code holen**: ein Code wie `K7QM-4XPA` (und ein QR-Code), den ein Freund oder du selbst auf einem anderen Computer mit *Freigabecode eingeben…* im Kadermenü eingibt, um den Kader hinzuzufügen. Ein Code funktioniert einmal, 30 Minuten lang. Was er überträgt, wird auf deinem Computer mit dem Code als Schlüssel verschlüsselt, daher sieht der Server weder den Code noch irgendetwas, das er lesen kann. Das Teilen einer Datei funktioniert weiterhin wie bisher.
- **Alles auf ein anderes Gerät übertragen** – *Einstellungen → Sichern → Mit einem Code senden…* sendet alle deine Daten auf dieselbe Weise. Die Eingabe des Codes auf dem anderen Gerät fragt nach, bevor dessen Daten ersetzt werden, und speichert vorher eine Sicherheitskopie.

## 1.12.2

- **Champions zu einer Gruppe hinzufügen** – ein Klick auf einen Champion, der schon in der Gruppe ist, nimmt ihn wieder heraus, sodass du einen Fehlklick in der Auswahl korrigieren kannst. Champions, die schon in der Gruppe sind, werden hervorgehoben.
- Das Rechtsklickmenü einer Kaderkarte zeigt ein Häkchen neben ihrer aktuellen Priorität.

## 1.12.1

- Die Änderung unter der Siegrate im Meta-Tab zeigt Hundertstelpunkte, wie das Diagramm: Ein Anstieg um 0,03 Punkte wird nicht mehr als „Keine Änderung“ angezeigt.

## 1.12.0

- **Schmale Fenster** – das Fenster lässt sich jetzt bis auf 420 × 520 verkleinern, um neben dem Spiel oder in einer Bildschirmecke zu sitzen. Die Seiten ordnen sich passend an: Unter 1100 Pixel Breite wird die Seitenleiste zu einer Symbolreihe, und unter 600 wandern die Tabs nach unten, Spalten stapeln sich und Seitenbereiche öffnen sich vom unteren Fensterrand.
- **Meta-Diagramm zoomt hinein** – Siegraten bewegen sich meist um Zehntelpunkte, daher skaliert das Diagramm jetzt nach dem Umfang ihrer Änderung, und die Bewegung wird sichtbar. Eine Siegrate, die sich nicht bewegt hat, behält die breitere Skala mit der 50-%-Linie.
- **Änderung über das ganze Diagramm** – die Änderung unter der Siegrate gilt jetzt seit dem frühesten angezeigten Tag (bis zu 30 Tage), nicht seit gestern. Sie zeigt „Keine Änderung“, wenn sie auf null gerundet wird, und Rückgänge sind rot (sie wurden grün angezeigt).
- Das erste Datum des Diagramms überlappt nicht mehr die untere Prozentangabe.
- Die **Zufallswahl** lost aus allen Champions, wenn noch keine deiner Gruppen Champions hat, und wechselt zurück, sobald du welche hinzufügst.

## 1.11.0

- **Draft** – eine neue Seite für die Championauswahl (Ctrl+9 oder die Seitenleiste). Wähle deine Seite, deinen Platz in der Pick-Reihenfolge und die Rollengruppe, die du spielst, und klicke dann Banns und Picks ein, sobald sie passieren: Jeder kommt in den nächsten Platz in Ranglisten-Reihenfolge (Banns, dann B1, R1, R2, B2…), oder ziehe ihn auf einen beliebigen Platz. Bei jedem Schritt werden deine Champions für diese Rolle eingestuft:
  - **Blind**, bevor dein Lane-Gegner gepickt ist: nach erwarteter Siegrate gegen alle, die deine Lane noch spielen könnten, gewichtet danach, wie oft OP.GG jeden gepickt sieht (gebannte und gepickte Champions fallen weg), mit einem Abzug für den Anteil derer, die ihn kontern. Die wahrscheinlichen Konter stehen bei jedem Pick.
  - **Gegen deinen Lane-Gegner**, sobald er gepickt ist: Deine Matchup-Notiz entscheidet, sonst die direkte Siegrate von OP.GG. Gegnerische Picks bekommen automatisch ihre wahrscheinlichste Rolle; klicke auf ein Rollensymbol, um sie festzulegen.
  - Deine Sterne und Priorität entscheiden bei knappem Gleichstand, deine Notizen gegen die anderen Gegner zählen ein wenig, und bis zu 3 Champions außerhalb deines Pools werden angezeigt, wenn sie besser abschneiden würden.
  - Während der Banns schlägt es Banns für deinen Pool vor und warnt, wenn dein Team nur normalen oder nur magischen Schaden hat.
  - Klicke auf einen Vorschlag, um ihn festzulegen.
