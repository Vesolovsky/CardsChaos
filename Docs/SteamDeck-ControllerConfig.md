# Steam Deck: domyślny config Steam Input i ikony przycisków

Gra czyta tylko klawiaturę i mysz (plus gałki pada, patrz niżej). Na Steam Decku Steam Input zamienia
przyciski Decka na klawisze według **oficjalnego configu gry**, a gra na Decku pokazuje w podpowiedziach
ikonę przycisku Decka zamiast nazwy klawisza. Żeby test Valve „Controller Glyphs” przeszedł, **config w
Steamworks musi dokładnie odpowiadać tabeli poniżej** (ta sama tabela jest w kodzie:
`Assets/Modules/Shared/Core/Services/Input/SteamDeckLayout.cs`). Zmieniasz jedno, zmieniasz drugie.

![Układ](SteamDeck-ControllerLayout.png)

| Przycisk Decka | Wyjście w Steam Input | W grze |
|---|---|---|
| Lewa gałka | Gamepad: lewy joystick | chodzenie |
| Prawa gałka | Gamepad: prawy joystick | obrót kamery |
| Prawy trackpad | As Mouse, klik = lewy przycisk myszy | kursor |
| Lewy trackpad | Scroll Wheel | przewijanie kart/albumu, zoom w podglądzie |
| R2 | lewy przycisk myszy | podnieś/połóż kartę, klik w UI |
| L2 | prawy przycisk myszy | zamknij podgląd; trzymany + trackpad = obrót kamery |
| A | Space | odwróć kartę |
| B | Escape | zamknij/wstecz |
| X | F | rzuć kartę |
| Y | B | album |
| L1 | U | ulepszenia |
| R1 | 5 | Muscle memory |
| D-pad góra / prawo / dół / lewo | 1 / 2 / 3 / 4 | Card magnet / Hand sort / Smart album open / Levitate |
| L3 | Left Shift | sprint |
| R3 | Z | zoom |
| View | Tab | ręka/stos |
| Menu | Escape | pauza |
| L4 (lewy tylny) | L | listy |

Pozostałe tylne przyciski (L5/R4/R5) i żyroskop zostają puste.

## Kolejność wdrożenia (ważne)

1. Najpierw wypuść build z tą zmianą (gałki pada jako ruch i obrót kamery działają dopiero od tego buildu).
2. Dopiero potem ustaw config w Steamworks. Stary build z nowym configiem nie obracałby kamery prawą gałką.

## Jak ustawić config (Steam, tryb deweloperski)

Nazwy opcji w kliencie Steam bywają zmieniane, więc mogą się minimalnie różnić.

1. Na Decku (lub w Big Picture na PC) włącz *Settings → System → Enable Developer Mode*, potem w sekcji
   *Developer* włącz *Steam Input Layout Dev Mode*.
2. Strona gry → ikona kontrolera (*Controller Settings*) → *Edit Layout*. Zacznij od szablonu
   *Gamepad with Mouse Trackpad* i przestaw przyciski według tabeli (przyciski na klawisze klawiatury,
   gałki zostają jako joysticki gamepada, lewy trackpad na *Scroll Wheel*).
3. Ikona zębatki → *Export Layout* → zapisz jako nowy layout (tytuł np. „CardsChaos – Official”).
   Jako developer gry dostaniesz opcję zapisania go jako konfiguracji oficjalnej/udostępnionej.
4. Steamworks → *Edit Steamworks Settings → Application → Steam Input* → domyślna konfiguracja: wybierz
   opublikowany layout (custom configuration), zapisz i **Publish** zmian aplikacji.
5. Na Decku: *Controller Settings* gry powinny pokazywać ten layout jako domyślny („Official”).

## Jak sprawdzić bez Decka

- W edytorze: menu **Vesolovsky → Steam Deck → Preview Steam Deck Prompts** (działa też w trakcie gry).
- W buildzie: uruchom z argumentem `-steamdeckprompts`.

## Lista testów na Decku

- [ ] HUD: najechanie na Album / Ulepszenia / Ręka i na skille pokazuje ikony Decka, nie klawisze.
- [ ] Hinty: „obróć kamerę” (prawa gałka), „rzuć kartę” (X), „otwórz album” (Y), „przewijaj karty” (lewy trackpad), skille gotowe (D-pad / R1).
- [ ] L4 otwiera i zamyka listy, a licznik listów w HUD pokazuje ikonę L4 (nie klawisz L).
- [ ] Ustawienia → sterowanie: ikony Decka, przyciski zmiany klawiszy wyszarzone.
- [ ] Prawa gałka obraca kamerę jednocześnie z ruchem kursora trackpadem; lewa gałka chodzi; nic się nie blokuje.
- [ ] L2 + trackpad dalej obraca kamerę jak prawy przycisk myszy.
- [ ] Na PC (bez Decka) wszystko wygląda i działa jak wcześniej.
