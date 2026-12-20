# Co nowego

Informacje o ostatnich wersjach po polsku. Wersje, których tu brakuje, są wyświetlane po angielsku (CHANGELOG.md).

## 1.16.0

- **Draft śledzi klienta League (Windows)** — włącz *Ustawienia → Integracja z klientem League* (jest wyłączona, dopóki tego nie zrobisz; aplikacja zapyta raz), a strona Draft sama uzupełni się z twojego wyboru bohaterów: wybory, bany, role twojej drużyny, bohaterowie, na których najeżdżają członkowie drużyny (wyblakli), a także zamiany kolejności wyborów, ról i bohaterów. Gdy zaczyna się wybór bohaterów, strona Draft pyta, czy go śledzić; na innych stronach powiadomienie proponuje jej otwarcie. Kliknij członka drużyny, aby zobaczyć najlepsze wybory na jego rolę spośród wszystkich bohaterów, a siebie, aby wrócić do swojej puli. Liczą się tylko drafty na Summoner's Rift (rankingowe, normalne z draftem, Clash); ARAM i inne tryby są pomijane. Aplikacja tylko odczytuje: Roster Control nigdy niczego nie klika ani nie zmienia w kliencie, a żadne dane nie opuszczają twojego komputera.

## 1.15.1

- **Roster Control na iPhonie i iPadzie** — aplikacja jest już w App Store, za darmo (iOS 15 lub nowszy). Aby przenieść skład, wyślij go kodem udostępniania (*Udostępnij…* w menu składu) i zeskanuj jego kod QR aparatem iPhone'a albo wyślij wszystkie dane przez *Ustawienia → Kopia zapasowa → Wyślij kodem…*. Na iPhonie i iPadzie dostępne są teraz napiwki w *Ustawienia → Wesprzyj rozwój*.

## 1.15.0

- **Napiwki na iPhonie i iPadzie** — *Ustawienia → Wesprzyj rozwój* oferuje teraz mały, średni lub duży napiwek przez App Store. Napiwki niczego nie odblokowują: wszystko pozostaje darmowe. W systemie Windows nadal otwiera się GitHub Sponsors.

## 1.14.1

- **Telefony i tablety** — tekst, który wychodził poza prawą krawędź ekranu, jest teraz zawijany (ostrzeżenie o obrażeniach w Drafcie, gry i zmiana na karcie Meta, uwaga o OP.GG w Kontrach i linia o sponsoringu w Ustawieniach), a priorytet na karcie składu jest skracany, zamiast nachodzić na współczynnik zwycięstw. Usunięcie bana lub przeciwnika nie zasłania już bohatera dużym przyciskiem ×, daty na wykresie Meta nie nachodzą już na siebie po chińsku, japońsku i koreańsku, a otwarcie bohatera na karcie Meta przewija do niej pasek kart.
- **Języki** — grupy ról nowego składu (Góra, Dżungla itd.) są nazywane w języku aplikacji, a etykiety *oczekiwany* i *ogółem* w Drafcie są przetłumaczone.

## 1.14.0

- **Języki** — Roster Control mówi teraz po angielsku (USA i Wielka Brytania), hiszpańsku (Hiszpania i Ameryka Łacińska), portugalsku (Brazylia), francusku, koreańsku, chińsku (uproszczonym i tradycyjnym) i japońsku. Uruchamia się w języku urządzenia (po angielsku, jeśli nie jest to żaden z nich); zmień go w *Ustawienia → Wygląd → Język*. Nazwy i opisy bohaterów, przedmiotów, run i umiejętności są w tym samym języku z oficjalnych tłumaczeń Riot, a wyszukiwanie po angielskich nazwach i przezwiskach nadal działa.
- **Wyślij opinię** — *Wyślij opinię…* na dole Ustawień pozwala zgłosić błąd lub zaproponować pomysł. Staje się zgłoszeniem (issue) na stronie projektu na GitHub, które możesz śledzić, z dołączoną wersją aplikacji i urządzeniem. Możesz dodać najnowszy dziennik aplikacji (twoja nazwa i foldery są usuwane) oraz adres e-mail do odpowiedzi, który pozostaje prywatny i nigdy nie jest pokazywany na GitHub.

## 1.13.0

- **Udostępnianie kodem** — *Udostępnij…* w menu składu ma teraz **Uzyskaj kod**: kod taki jak `K7QM-4XPA` (i kod QR), który znajomy — albo ty na innym komputerze — wpisuje przez *Wpisz kod udostępniania…* w menu składu, aby dodać skład. Kod działa raz, przez 30 minut. Przesyłane dane są szyfrowane na twoim komputerze z kodem jako kluczem, więc serwer nigdy nie widzi kodu ani niczego, co mógłby odczytać. Udostępnianie pliku działa jak dotąd.
- **Przeniesienie wszystkiego na inne urządzenie** — *Ustawienia → Kopia zapasowa → Wyślij kodem…* wysyła w ten sam sposób wszystkie twoje dane. Wpisanie kodu na drugim urządzeniu wymaga potwierdzenia przed zastąpieniem danych, a najpierw zapisywana jest kopia bezpieczeństwa.

## 1.12.2

- **Dodawanie bohaterów do grupy** — kliknięcie bohatera, który już jest w grupie, ponownie go z niej usuwa, więc możesz poprawić przypadkowe kliknięcie w wyborze. Bohaterowie już obecni w grupie są podświetleni.
- Menu prawego przycisku karty składu pokazuje znacznik przy jej obecnym priorytecie.

## 1.12.1

- Zmiana pod współczynnikiem zwycięstw na karcie Meta pokazuje setne części punktu, tak jak wykres: wzrost o 0,03 pkt nie jest już pokazywany jako „Bez zmian”.

## 1.12.0

- **Wąskie okna** — okno można teraz zmniejszyć do 420 × 520, aby stało obok gry lub w rogu ekranu. Strony przestawiają się, aby się zmieścić: poniżej 1100 pikseli szerokości pasek boczny zmienia się w rząd ikon, a poniżej 600 karty przechodzą na dół, kolumny układają się jedna pod drugą, a panele boczne otwierają się od dołu okna.
- **Wykres na karcie Meta się przybliża** — współczynniki zwycięstw zwykle zmieniają się o dziesiąte części punktu, więc wykres dopasowuje teraz skalę do tego, jak bardzo się zmieniły, i ruch jest widoczny. Współczynnik zwycięstw, który się nie zmienił, zachowuje szerszą skalę z linią 50%.
- **Zmiana z całego wykresu** — zmiana pod współczynnikiem zwycięstw liczy się teraz od najwcześniejszego pokazanego dnia (do 30 dni), a nie od wczoraj. Pokazuje „Bez zmian”, gdy po zaokrągleniu wynosi zero, a spadki są czerwone (były pokazywane na zielono).
- Pierwsza data na wykresie nie nachodzi już na dolną wartość procentową.
- **Losowy wybór** losuje spośród wszystkich bohaterów, gdy żadna z twoich grup nie ma jeszcze bohaterów, i wraca do grup, gdy jakichś dodasz.

## 1.11.0

- **Draft** — nowa strona na wybór bohaterów (Ctrl+9 lub pasek boczny). Wybierz stronę, swoje miejsce w kolejności wyborów i grupę roli, na której grasz, a potem klikaj bany i wybory na bieżąco: każdy trafia do kolejnego miejsca w kolejności rankingowej (bany, potem B1, R1, R2, B2…), albo przeciągnij go na dowolne miejsce. Na każdym etapie twoi bohaterowie na tę rolę są uszeregowani:
  - **W ciemno**, zanim zostanie wybrany twój rywal z linii: według oczekiwanego współczynnika zwycięstw przeciw wszystkim, którzy wciąż mogą zagrać na twojej linii, ważonego tym, jak często OP.GG widzi wybór każdego z nich (zbanowani i wybrani bohaterowie odpadają), z karą za odsetek tych, którzy go kontrują. Prawdopodobne kontry są podane przy każdym wyborze.
  - **Przeciw rywalowi z linii**, gdy zostanie wybrany: decyduje twoja notatka o pojedynku, a w przeciwnym razie bezpośredni współczynnik zwycięstw z OP.GG. Wybory przeciwnika automatycznie dostają najbardziej prawdopodobną rolę; kliknij ikonę roli, aby ją ustawić.
  - Twoje gwiazdki i priorytet rozstrzygają niemal remisy, twoje notatki przeciw pozostałym przeciwnikom liczą się trochę, a maksymalnie 3 bohaterów spoza twojej puli pojawia się, gdy poradziliby sobie lepiej.
  - Podczas banów proponuje bany dla twojej puli i ostrzega, gdy twoja drużyna ma tylko obrażenia fizyczne lub tylko magiczne.
  - Kliknij propozycję, aby ją zatwierdzić.
