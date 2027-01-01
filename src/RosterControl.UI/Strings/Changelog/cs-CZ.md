# Co je nového

Poznámky k nedávným verzím v češtině. Verze, které tu chybí, se zobrazují v angličtině (CHANGELOG.md).

## 1.21.0

- **Plán kontr** — nová stránka pro šampiony, kterými odpovídáš na každého nepřítele: vyber roli, otevři libovolného šampiona a přidej své odpovědi, první volbu jako první, každou s poznámkou a mírou výher dané dvojice z OP.GG. S vyplněním pomáhají návrhy z OP.GG (nejdřív šampioni z tvé soupisky pro danou roli). V *Draftu* se tvůj plán ukáže, když tvůj soupeř v linii potvrdí výběr, a jeho volby jsou označené; *Upravit plán* ho otevře. Plán je v tvých zálohách a synchronizuje se mezi tvými zařízeními.

## 1.20.0

- **Předměty ze Slzy a to, v co se promění** — Archandělova hůl, Manamune, Nástup zimy a Šepotající čelenka teď po najetí myší ukazují předmět, v který se promění (Andělská náruč, Muramana, Obrozima, Diadém písní), s jeho úplným popisem, protože ho nejde koupit. Kalkulačka schopností, křivka síly, *Porovnat* i karta *Atributy* sestavy počítají manu ze Slzy, jak se stackuje, a potom vylepšený předmět, z odhadu asi 6 úrovní po Slze (koupené při prvním návratu do základny, pokud ji sestava nemá dřív). Změníš to pro každou sestavu pod křivkou síly. Šepotající čelenka se teď nabízí i jako další předmět.
- **Čitelný světlý motiv** — na světlém motivu se barvy výher a proher, rolí, zběhlosti a schopností ztmaví, aby se dobře četly (a po přepnutí zpět se zase zesvětlí), a tvoje barva zvýraznění teď prochází celou aplikací, zatímco *Hlavní* si drží své zlato.
- **Vyber si karty** — na iPhonu a Duo vybereš v *Nastavení → Karty* čtyři stránky na liště karet; ostatní zůstanou pod *Více*.
- **Drobnosti** — vybraný filtr role dostane barvu role, štítek priority karty soupisky se přesune na vlastní řádek místo aby byl uříznutý, řádky, které se posouvají do strany, na okrajích slábnou a nápovědy na dotykových displejích říkají *klepni*.

## 1.19.1

- **Opravy synchronizace** — připojení k synchronizaci na zařízení, které už má data, teď nabízí vedle *Připojit a sloučit* i *Nahradit data tohoto zařízení* a sloučení spojí soupisky se stejným názvem v jednu (první soupiska nového telefonu už nezůstane vedle synchronizované jako druhá *Má soupiska*). Synchronizované zařízení se už nesynchronizuje znovu každých pár sekund (nápis *Uloženo* pořád blikal) a na složeném iPhonu Duo se nabídka *Více* posouvá, když se do ní řádky nevejdou.

## 1.19.0

- **Buildy z galerie pro tvé soupisky** — každé pondělí se nahoře na stránce *Galerie buildů* ukážou nejkopírovanější nové buildy z galerie pro šampiony z tvých soupisek (pro roli jejich skupiny) a když nějaké jsou, dostaneš upozornění. Vybírají se na tvém zařízení z nových buildů týdne, takže tvé soupisky se nikam neposílají. Skryj je do příštího týdne křížkem ×, nebo je vypni v *Nastavení*.

## 1.18.0

- **Galerie buildů** — sdílej své buildy a kopíruj buildy ostatních. Zveřejni build z jeho nabídky na záložce *Buildy* šampiona (klikni pravým tlačítkem, na dotykové obrazovce stiskni a podrž) s krátkým popisem a případně i přezdívkou; tvé poznámky zůstanou soukromé. Galerii procházej shora na záložce *Buildy* nebo na nové stránce *Galerie buildů*: nejvíce kopírované nebo nejnovější, podle role, z tohoto patche a dvou předchozích (nebo i starší). *Kopírovat do mých buildů* uloží vybraný jako tvůj vlastní. Zveřejněný build můžeš změnit a aktualizovat, nebo ho odstranit ze stejné nabídky. Kdokoli může build nahlásit a hlášení se kontrolují. Zkopírované buildy sledují svého autora: když ho autor aktualizuje, jeho karta napíše, co se změnilo, a *Aktualizovat* aktualizaci přinese; pokud je upravená i tvá kopie, ponech si ji a aktualizaci přidej jako samostatný build.
- **Synchronizace mezi zařízeními** — měj své soupisky, buildy, souboje, poznámky a tier listy stejné na PC, Macu, iPhonu, iPadu i Androidu. Zapni ji v *Nastavení → Synchronizace mezi zařízeními*, pak vyber *Přidat zařízení* a na druhém zařízení zadej kód (nebo naskenuj QR kód); účet není potřeba. Změny se synchronizují samy pár sekund po provedení, položku po položce, takže úpravy různých věcí na dvou zařízeních zůstanou obě. Tvá data se před odesláním šifrují ve tvém zařízení a server je nemůže přečíst. *Zastavit synchronizaci* ji vypne na jednom zařízení; *Zastavit všude* smaže i synchronizovanou kopii. Nastavení vypisuje tvá zařízení: můžeš je přejmenovat, nebo odebrat to, které už nepoužíváš — přestane se synchronizovat a ponechá si svá data a ostatní zařízení samy přejdou na nový klíč. Když se připojí nějaké zařízení, ostatní to oznámí.
- **Odpovědi na tvou zpětnou vazbu** — zpětná vazba, kterou odešleš, se teď zobrazuje v *Nastavení → Tvoje zpětná vazba*: zda je otevřená, hotová nebo opravená (a v které verzi) a odpovědi vývojáře, s upozorněním, když se něco změní. Aplikace kontroluje jednou denně. Zpětnou vazbu odeslanou dřívějšími verzemi lze dál sledovat na GitHubu.

## 1.17.0

- **Roster Control na Macu** — verze pro Mac s Apple Silicon (M1 a novější), podepsaná a ověřená společností Apple: stáhni *RosterControl-osx-Portable.zip* z vydání na GitHubu nebo z webu, otevři ho a přetáhni *Roster Control* do Aplikací. Má vše, co aplikace pro Windows, kromě propojení s klientem League (to přijde později), s klávesovými zkratkami ⌘, lištou nabídek, ⇧⌘Space pro rychlý náhled z jakékoli aplikace a tvými daty v Knihovně tvého účtu na Macu. Aktualizuje se sama jako aplikace pro Windows. Soupisky přeneseš přes *Poslat kódem* nebo soubor se zálohou.
- **Dalších deset jazyků** — němčina, italština, polština, čeština, maďarština, rumunština, řečtina, ruština, turečtina a vietnamština: aplikace, Co je nového i web. Roster Control se řídí jazykem tvého systému, nebo si jazyk vyber v *Nastavení → Zobrazení → Jazyk*.
- **Hlášení chyb, jen pokud souhlasíš** — když se něco pokazí, aplikace nabídne odeslání hlášení, aby se to dalo opravit (a po pádu při příštím otevření). Hlášení obsahuje chybu, kde v aplikaci nastala, verzi aplikace a typ zařízení; složky, e-mailové adresy a Riot ID se odstraní a nic neprozradí, kdo hlášení poslal. Zvol *Pokaždé se zeptat*, *Vždy odeslat* nebo *Nikdy neodesílat* v *Nastavení → Hlášení chyb*.
- **Předměty: řazení a filtrování podle libovolného atributu** — tabulka se sloupcem pro každý atribut (vyber sloupce, kliknutím na záhlaví řadíš), řazení podle libovolného atributu s hodnotou na každé dlaždici, volitelné minimum u každého filtru atributu (třeba alespoň 80 AP), *Na 1 000 zlaťáků* pro nalezení nejlevnějších zdrojů atributu, filtry podle toho, co dělají pasivní efekty (při zásahu, štít, léčení, zpomalení, kouzelná čepel, těžká zranění…), atributy z pasivních efektů ve vlastních sloupcích (oddělené od atributů předmětu) a *Změněno v tomto patchi* pro to, co Riot od minulého patche změnil.
- **Atributy sady předmětů podle úrovně a porovnání dvou buildů** — nová záložka *Atributy* buildu sečte bloky, které zaškrtneš (na začátku klíčový blok): základní atributy (zdraví, mana, útočné poškození, brnění, odolnost vůči magii, rychlost útoků, rychlost pohybu) na každé úrovni od 1 do 18 včetně vlastních atributů šampiona, nebo jen z předmětů, a vše ostatní — sílu schopností, zrychlení, průraznost, co můžou poskytnout pasivní efekty — jako jeden sečtený seznam výhod s předměty, které je dávají, plus všechny pasivní a aktivní efekty. V *Porovnat* ukazují dva buildy + a − u každého základního atributu na každé úrovni a u každé výhody, rozdíl ve zlaťácích a jejich pasivní a aktivní efekty jako rozdíl. Telefony ukazují jednu úroveň najednou s posuvníkem.
- **Předměty z Arény a událostí nepřekážejí** — předměty prodávané jen v Aréně, událostech ARAM a dalších speciálních režimech se už nezobrazují na stránce *Předměty* ani v obchodě s předměty u buildu (několik bylo dokonce uvedeno jako předměty pro Vyvolávačův žleb). Chceš-li je vidět, zapni *Předměty speciálních režimů*.
- **Tier listy** — nová stránka *Tier listy*: vytvoř si jich, kolik chceš (jeden pro každou roli, nebo jen pro zábavu), přetahuj šampiony do S, A, B, C a D, přejmenovávej, přebarvuj, přidávej nebo odebírej tiery a ulož nebo sdílej seznam jako obrázek. Tier listy jsou součástí tvých záloh.
- **Grafy mety** — záložka *Meta* šampiona zobrazuje v grafu poměr výher, výběrů nebo banů za poslední dny, *Atributy šampionů* ukazují šampiony, kteří v tomto patchi nejvíc stoupli a klesli (podle poměru výher nebo výběrů, každý s malou čárou trendu; kliknutím na jednoho otevřeš jeho záložku *Meta*) a *Kontry* ukazují jako sloupec poměr výher každé možnosti proti soupeřům, které jsi zadal, s podrobnostmi k jednotlivým soupeřům po najetí myší. Na dotykové obrazovce klepnutím na graf zobrazíš hodnotu a tažením po něm se posouváš.
- **Co každý patch změnil, tvé první** — *Rozbor patche* teď vypisuje všechny šampiony, jejichž čísla se v nejnovějším patchi změnila, spočítané z herních souborů: základní atributy, přebíjení, ceny a čísla schopností, před → po, každé označené jako posílení, oslabení nebo úprava. Šampioni z tvé soupisky jsou první, s mírami výher, výběrů a zákazů z OP.GG v minulém patchi oproti novému; pokles o 1,5 bodu a víc je označen, s *Najít alternativy* pro danou roli. Banner počítá tvé změněné šampiony a stránka změněného šampiona ukazuje štítek *Posílen / Oslaben v patchi …*.
- **Rozbor patche: i předměty, runy a kouzla přivolávače** — *Rozbor patche* teď uvádí také předměty, runy a kouzla přivolávače, které se v nejnovějším patchi změnily, od A do Z, se stejnými kartami jako *Příští patch*: čísla před → po se štítky buff/nerf a text s odebranými slovy přeškrtnutými a novými zvýrazněnými. Čipy nahoře vybírají, co se zobrazí.
- **Příští patch, než vyjde** — nová stránka *Příští patch* ukazuje, co testovací server (PBE) mění oproti živým serverům, podle herních souborů: všechny změněné šampiony A–Z (základní atributy, přebíjení, ceny a čísla schopností, označené jako posílení, oslabení nebo úprava), nové a odebrané předměty s jejich atributy a zlaťáky jako čísly a jejich textem s odebranými slovy přeškrtnutými a novými zvýrazněnými, runy a vyvolávačova kouzla a tvé uložené buildy, které používají něco změněného. U každé změny je uvedeno, kdy ji naposledy změnil testovací build a co se vrátilo do stavu živých serverů. Tečka u *Příští patch* znamená, že nový testovací build od tvé poslední návštěvy něco změnil.
- **Souboj v linii: tvůj protivník v linii na první pohled** — nová stránka *Souboj v linii*: vyber svého protivníka v linii a uvidíš jeho schopnosti (cooldown na každé úrovni, cenu a dosah; klepnutím na jednu zobrazíš celý text) a základní atributy na libovolné úrovni, včetně růstu za úroveň. Přidej svého šampiona a uvidíš oba vedle sebe, s vyšším atributem vyznačeným barvou, plus úrovně každé ultimátky na 6, 11 a 16 a tvé poznámky k souboji. Otevři ji z nabídky, z vyhledávání nebo z jakéhokoli souboje na záložce *Souboje* šampiona. Záložka *Soupeř* v rychlém náhledu teď ukazuje stejný přehled a funguje i bez předchozího výběru tvého šampiona. U každého porovnávaného základního atributu je sloupec, který roste od středu směrem k tomu, kdo vede, tím dál, čím větší je náskok.
- **Drobnosti** — hledání v *Předměty* najde i slova v textu předmětu, vyhledávací pole počkají, až přestaneš psát, a na telefonech a v malých oknech se posouvá celá stránka a řádek hledání zůstává nahoře.

## 1.16.0

- **Draft sleduje klienta League (Windows)** — zapni *Nastavení → Propojení s klientem League* (dokud to neuděláš, je vypnuté; aplikace se zeptá jednou) a stránka Draft se sama vyplňuje z tvého výběru šampionů: výběry, zákazy, role tvého týmu, šampioni, na které spoluhráči najíždějí (vybledle), a výměny pořadí výběru, rolí a šampionů. Když začne výběr šampionů, stránka Draft se zeptá, zda ho má sledovat; na jiných stránkách nabídne oznámení, že ji otevře. Kliknutím na spoluhráče zobrazíš nejlepší výběry pro jeho roli ze všech šampionů a kliknutím na sebe se vrátíš ke svému repertoáru. Počítají se jen drafty na Vyvolávačově žlebu (hodnocené, normální draft, Clash); ARAM a ostatní režimy zůstávají stranou. Jen čte: Roster Control v klientovi nikdy na nic neklikne ani nic nezmění a nic neopustí tvůj PC.

## 1.15.1

- **Roster Control na iPhonu a iPadu** — aplikace je teď v App Store, zdarma (iOS 15 nebo novější). Chceš-li přenést svou soupisku, pošli ji sdílecím kódem (*Sdílet…* v nabídce soupisky) a naskenuj její QR kód fotoaparátem iPhonu, nebo pošli všechna svá data přes *Nastavení → Záloha → Poslat kódem…*. Na iPhonu a iPadu je teď dostupné spropitné v *Nastavení → Podpořit vývoj*.

## 1.15.0

- **Spropitné na iPhonu a iPadu** — *Nastavení → Podpořit vývoj* teď nabízí malé, střední nebo velké spropitné přes App Store. Spropitné nic neodemyká: vše zůstává zdarma. Ve Windows se dál otevírá GitHub Sponsors.

## 1.14.1

- **Telefony a tablety** — text, který přetékal přes pravý okraj obrazovky, se teď zalamuje (varování o poškození v Draftu, hry a změna na záložce Meta, poznámka OP.GG v Kontrách a řádek o sponzorství v Nastavení) a priorita na kartě soupisky se zkracuje, místo aby zasahovala pod míru výher. Odebrání zákazu nebo soupeře už neskrývá šampiona za velkým tlačítkem ×, data v grafu na záložce Meta se v čínštině, japonštině a korejštině už nepřekrývají a otevření šampiona na záložce Meta k ní posune řadu záložek.
- **Jazyky** — skupiny rolí nové soupisky (Horní, Džungle a tak dále) se pojmenují v jazyce aplikace a popisky *očekáváno* a *celkově* v Draftu jsou přeložené.

## 1.14.0

- **Jazyky** — Roster Control teď mluví anglicky (USA a Spojené království), španělsky (Španělsko a Latinská Amerika), brazilskou portugalštinou, francouzsky, korejsky, zjednodušenou a tradiční čínštinou a japonsky. Spustí se v jazyce tvého zařízení (v angličtině, pokud to není žádný z nich); změníš ho v *Nastavení → Zobrazení → Jazyk*. Názvy a popisy šampionů, předmětů, run a schopností přicházejí ve stejném jazyce z vlastních překladů Riotu a vyhledávání podle anglických názvů a přezdívek dál funguje.
- **Odeslat zpětnou vazbu** — *Odeslat zpětnou vazbu…* dole v Nastavení nahlásí chybu nebo navrhne nápad. Stane se z toho issue na stránce projektu na GitHubu, které můžeš sledovat, s přiloženou verzí aplikace a zařízením. Můžeš přidat nedávný protokol aplikace (tvé jméno a složky se odstraní) a e-mailovou adresu pro odpověď, která zůstane soukromá a na GitHubu se nikdy nezobrazí.

## 1.13.0

- **Sdílení kódem** — *Sdílet…* v nabídce soupisky má teď **Získat kód**: kód jako `K7QM-4XPA` (a QR kód), který přítel, nebo ty na jiném počítači, zadá přes *Zadat sdílecí kód…* v nabídce soupisky a přidá si soupisku. Kód funguje jednou, po dobu 30 minut. To, co přenáší, se na tvém počítači zašifruje s kódem jako klíčem, takže server nikdy nevidí kód ani nic, co by dokázal přečíst. Sdílení souborem funguje jako dřív.
- **Přesun všeho na jiné zařízení** — *Nastavení → Záloha → Poslat kódem…* stejným způsobem pošle všechna tvá data. Zadání kódu na druhém zařízení se před nahrazením jeho dat zeptá a nejdřív uloží bezpečnostní zálohu.

## 1.12.2

- **Přidání šampionů do skupiny** — kliknutí na šampiona, který už ve skupině je, ho zase odebere, takže ve výběru můžeš opravit omylem kliknutí. Šampioni, kteří už ve skupině jsou, jsou zvýraznění.
- Kontextová nabídka karty soupisky ukazuje zaškrtnutí u její aktuální priority.

## 1.12.1

- Změna pod mírou výher na záložce Meta ukazuje setiny bodu, stejně jako graf: nárůst o 0,03 bodu už nehlásí „Beze změny“.

## 1.12.0

- **Úzká okna** — okno teď jde zmenšit až na 420 × 520, aby se vešlo vedle hry nebo do rohu obrazovky. Stránky se přeuspořádají: pod šířkou 1100 pixelů se z postranního panelu stane řada ikon a pod 600 se záložky přesunou dolů, sloupce se seřadí pod sebe a boční panely se otevírají ze spodní části okna.
- **Graf na záložce Meta se přibližuje** — míry výher se obvykle mění o desetiny bodu, takže graf se teď přizpůsobí tomu, jak moc se změnily, a pohyb je vidět. Míra výher, která se nepohnula, si ponechá širší měřítko s čarou 50 %.
- **Změna za celý graf** — změna pod mírou výher je teď od nejstaršího zobrazeného dne (až 30 dní), ne od včerejška. Když se zaokrouhlí na nulu, hlásí „Beze změny“, a poklesy jsou červené (zobrazovaly se zeleně).
- První datum v grafu se už nepřekrývá se spodním procentem.
- **Náhodný výběr** losuje ze všech šampionů, když žádná z tvých skupin zatím nemá šampiony, a jakmile nějaké přidáš, přepne se zpět.

## 1.11.0

- **Draft** — nová stránka pro výběr šampionů (Ctrl+9 nebo postranní panel). Vyber svou stranu, své místo v pořadí výběru a skupinu rolí, kterou hraješ, a pak naklikej zákazy a výběry, jak probíhají: každý jde na další pozici v pořadí hodnocených her (zákazy, pak B1, R1, R2, B2…), nebo ho přetáhni na libovolnou pozici. V každém kroku se tví šampioni pro danou roli seřadí:
  - **Naslepo**, než je vybrán tvůj soupeř v linii: podle očekávané míry výher proti všem, kdo ještě může hrát tvou linii, vážené podle toho, jak často OP.GG každého vidí vybraného (zakázaní a vybraní šampioni vypadnou), s penalizací za podíl těch, kteří ho kontrují. Pravděpodobné kontry jsou uvedeny u každého výběru.
  - **Proti soupeři v linii**, jakmile je vybrán: rozhoduje tvá poznámka k souboji, jinak míra výher ze vzájemných soubojů z OP.GG. Nepřátelské výběry automaticky dostanou svou nejpravděpodobnější roli; kliknutím na ikonu role ji nastavíš.
  - Tvé hvězdy a priorita rozhodují při téměř shodě, tvé poznámky proti ostatním soupeřům se trochu započítávají a až 3 šampioni mimo tvůj repertoár se ukážou, když by si vedli lépe.
  - Během zákazů navrhuje zákazy pro tvůj repertoár a varuje, když má tvůj tým jen fyzické nebo jen magické poškození.
  - Kliknutím na návrh ho potvrdíš.
