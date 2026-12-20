# Noutăți

Notele versiunilor recente în limba română. Versiunile care lipsesc de aici apar în engleză (CHANGELOG.md).

## 1.16.0

- **Draftul urmărește clientul League (Windows)** — activează *Setări → Integrarea cu clientul League* (e dezactivată până o activezi; aplicația te întreabă o dată), iar pagina Draft se completează singură din selecția campionilor: alegerile, interdicțiile, rolurile echipei tale, campionii peste care trec coechipierii (estompați) și schimburile de ordine de alegere, rol și campion. Când începe o selecție a campionilor, pagina Draft te întreabă dacă s-o urmărească; pe alte pagini, o notificare îți propune s-o deschizi. Fă clic pe un coechipier pentru a vedea cele mai bune alegeri pentru rolul lui dintre toți campionii și pe tine pentru a reveni la repertoriul tău. Contează doar drafturile de pe Riftul Invocatorului (clasat, draft normal, Clash); ARAM și celelalte moduri sunt ignorate. Doar citește: Roster Control nu face niciodată clic și nu schimbă nimic în client, iar nimic nu părăsește PC-ul tău.

## 1.15.1

- **Roster Control pe iPhone și iPad** — aplicația e acum în App Store, gratuită (iOS 15 sau mai nou). Pentru a-ți aduce lotul, trimite-l cu un cod de partajare (*Partajează…* în meniul lotului) și scanează codul QR cu camera iPhone-ului sau trimite toate datele cu *Setări → Copie de rezervă → Trimite cu un cod…*. Pe iPhone și iPad, donațiile din *Setări → Susține dezvoltarea* sunt acum disponibile.

## 1.15.0

- **Donații pe iPhone și iPad** — *Setări → Susține dezvoltarea* oferă acum o donație mică, medie sau mare prin App Store. Donațiile nu deblochează nimic: totul rămâne gratuit. Pe Windows se deschide în continuare GitHub Sponsors.

## 1.14.1

- **Telefoane și tablete** — textul care ieșea dincolo de marginea din dreapta a ecranului trece acum pe rândul următor (avertismentul de daune din Draft, meciurile și schimbarea din fila Meta, nota OP.GG din Contracarări și rândul de sponsorizare din Setări), iar prioritatea unui card de lot e scurtată în loc să intre sub rata lui de victorie. Eliminarea unei interdicții sau a unui inamic nu mai ascunde campionul în spatele unui buton × mare, datele din graficul Meta nu se mai suprapun în chineză, japoneză și coreeană, iar deschiderea unui campion pe fila Meta derulează filele până la ea.
- **Limbi** — grupurile de rol ale unui lot nou (Sus, Junglă și așa mai departe) sunt denumite în limba aplicației, iar etichetele *așteptat* și *general* din Draft sunt traduse.

## 1.14.0

- **Limbi** — Roster Control vorbește acum engleză (SUA și Marea Britanie), spaniolă (Spania și America Latină), portugheză braziliană, franceză, coreeană, chineză simplificată și tradițională și japoneză. Pornește în limba dispozitivului tău (engleză dacă nu e una dintre acestea); o poți schimba din *Setări → Afișare → Limbă*. Numele și descrierile campionilor, obiectelor, runelor și abilităților vin în aceeași limbă din traducerile Riot, iar căutarea după numele și poreclele în engleză funcționează în continuare.
- **Trimite feedback** — *Trimite feedback…* din partea de jos a Setărilor raportează o eroare sau sugerează o idee. Devine un tichet pe pagina GitHub a proiectului pe care îl poți urmări, cu versiunea aplicației și dispozitivul atașate. Poți adăuga jurnalul recent al aplicației (numele și dosarele tale sunt eliminate) și o adresă de e-mail pentru un răspuns, care rămâne privată și nu apare niciodată pe GitHub.

## 1.13.0

- **Partajare cu un cod** — *Partajează…* din meniul lotului are acum **Obține un cod**: un cod ca `K7QM-4XPA` (și un cod QR) pe care un prieten, sau tu pe alt computer, îl introduce cu *Introdu un cod de partajare…* din meniul lotului pentru a adăuga lotul. Un cod funcționează o dată, timp de 30 de minute. Ce transportă e criptat pe computerul tău cu codul drept cheie, deci serverul nu vede niciodată codul sau ceva ce poate citi. Partajarea unui fișier funcționează în continuare ca înainte.
- **Mută totul pe alt dispozitiv** — *Setări → Copie de rezervă → Trimite cu un cod…* trimite toate datele tale în același fel. Introducerea codului pe celălalt dispozitiv cere confirmare înainte de a-i înlocui datele și salvează mai întâi o copie de siguranță.

## 1.12.2

- **Adaugă campioni într-un grup** — un clic pe un campion care e deja în grup îl scoate din nou, ca să poți corecta un clic greșit în selector. Campionii care sunt deja în grup sunt evidențiați.
- Meniul de clic dreapta al unui card de lot arată o bifă lângă prioritatea lui actuală.

## 1.12.1

- Schimbarea de sub rata de victorie din fila Meta arată sutimi de punct, ca graficul: o creștere de 0,03 puncte nu mai apare ca „Nicio schimbare”.

## 1.12.0

- **Ferestre înguste** — fereastra poate fi acum micșorată până la 420 × 520, ca să stea lângă joc sau într-un colț al ecranului. Paginile se rearanjează ca să încapă: sub 1100 de pixeli lățime, bara laterală devine un rând de pictograme, iar sub 600 filele se mută jos, coloanele se așază una sub alta și panourile laterale se deschid din partea de jos a ferestrei.
- **Graficul din fila Meta face zoom** — ratele de victorie se mișcă de obicei cu zecimi de punct, așa că graficul se scalează acum după cât s-au schimbat, iar mișcarea se vede. O rată de victorie care nu s-a mișcat păstrează scala mai largă, cu linia de 50%.
- **Schimbarea pe tot graficul** — schimbarea de sub rata de victorie este acum față de cea mai veche zi afișată (până la 30 de zile), nu față de ieri. Apare ca „Nicio schimbare” când se rotunjește la zero, iar scăderile sunt roșii (erau afișate cu verde).
- Prima dată din grafic nu se mai suprapune cu procentul de jos.
- **Alegere aleatorie** extrage din toți campionii când niciunul dintre grupurile tale nu are încă campioni și revine când adaugi câțiva.

## 1.11.0

- **Draft** — o pagină nouă pentru selecția campionilor (Ctrl+9 sau bara laterală). Alege-ți partea, locul în ordinea de alegere și grupul de rol pe care îl joci, apoi introdu interdicțiile și alegerile pe măsură ce au loc: fiecare intră în următorul loc în ordinea clasată (interdicții, apoi B1, R1, R2, B2…) sau trage pe orice loc. La fiecare pas, campionii tăi pentru acel rol sunt clasați:
  - **Orb**, înainte să fie ales adversarul tău de culoar: după rata de victorie așteptată contra tuturor celor care ar mai putea juca pe culoarul tău, ponderată după cât de des îi vede OP.GG aleși (campionii interziși și aleși ies din calcul), cu o penalizare pentru procentul dintre ei care îl contracarează. Contracarările probabile sunt listate la fiecare alegere.
  - **Contra adversarului tău de culoar**, odată ales: decide notița ta de confruntare, altfel rata de victorie directă de pe OP.GG. Alegerile inamice primesc automat rolul cel mai probabil; fă clic pe o pictogramă de rol pentru a-l seta.
  - Stelele și prioritatea ta departajează aproape-egalitățile, notițele tale contra celorlalți inamici contează puțin, iar până la 3 campioni din afara repertoriului tău apar atunci când s-ar descurca mai bine.
  - În timpul interdicțiilor sugerează interdicții pentru repertoriul tău și te avertizează când echipa ta are doar daune fizice sau doar daune magice.
  - Fă clic pe o sugestie pentru a o bloca.
