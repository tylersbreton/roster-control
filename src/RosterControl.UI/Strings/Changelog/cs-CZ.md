# Co je nového

Poznámky k nedávným verzím v češtině. Verze, které tu chybí, se zobrazují v angličtině (CHANGELOG.md).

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
