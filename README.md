# Wydatki

Prosta aplikacja konsolowa i webowa w C# do domowych wydatków. Dane, kategorie, reguły,
miesięczne budżety, stałe kursy i historia importów są w jednym pliku JSON,
bez bazy danych. Aplikacja nie korzysta z zewnętrznych bibliotek ani usług;
projekt testowy używa xUnit i lokalnego hosta testowego ASP.NET Core.

## Wersja webowa

Logika i format JSON znajdują się w bibliotece `src/Wydatki.Core`, wspólnej dla
konsoli (`src/Wydatki`) i ASP.NET Core MVC (`src/Wydatki.Web`). Konsola zachowuje
dotychczasowe polecenia. Web nie wymaga bazy danych ani bibliotek JavaScript;
prosty arkusz CSS jest lokalny, więc strony działają także bez internetu.

Biblioteka udostępnia też `CsvImporter.ImportAsync(path, data, cancellationToken)`:
odczyt pliku jest asynchroniczny i obsługuje anulowanie, a parsowanie pozostaje
synchroniczne we wspólnej logice. Dotychczasowe metody `Import` nadal działają;
obie wersje dzielą walidację i historię duplikatów. Próba usunięcia chronionej
kategorii `Bez kategorii` zgłasza `InvalidOperationException`, który web zamienia
na polski komunikat na stronie ustawień, bez zapisu danych i bez błędu 500.

Po zbudowaniu solucji, z katalogu głównego repozytorium:

```sh
dotnet src/Wydatki.Web/bin/Debug/net10.0/Wydatki.Web.dll --urls http://127.0.0.1:5080
```

Otwórz `http://127.0.0.1:5080`. Dostępne strony:

- `/`: raport z wyborem miesiąca, sumą w PLN i czerwonym ostrzeżeniem przy
  przekroczeniu budżetu. Brak kursu wyświetla komunikat z linkiem do ustawień,
  bez częściowej, zaniżonej sumy.
- `/Import`: upload CSV do 5 MB; wynik zawiera liczbę zaimportowanych wierszy,
  numery i powody błędów oraz informację o ponownym imporcie identycznych bajtów.
- `/Transactions`: wszystkie transakcje (także wpływy), filtrowane po miesiącu
  i aktualnie przypisanej kategorii, z masowym przypisaniem płatnika i podziału
  oraz filtrem nieprzypisanych wydatków. Kwoty pozostają w walucie transakcji.
- `/Settlement`: miesięczne salda domowników i minimalna lista przelewów w PLN,
  z ostrzeżeniem o pominiętych wydatkach i linkiem do ich uzupełnienia.
- `/Settings`: dodawanie domowników oraz dodawanie i usuwanie kategorii, reguł, budżetów i kursów. Budżet
  lub kurs dla istniejącej pozycji zastępuje poprzednią wartość. Błędy kwot,
  ujemny budżet i niedodatni kurs pojawiają się przy odpowiednim polu.

Domyślnie web używa `wydatki.json` w **bieżącym katalogu**, tak jak konsola.
Ścieżkę zmienia ustawienie `Expenses:DataPath` (w `appsettings.json`, zmiennej
środowiskowej `Expenses__DataPath` albo argumencie). Dla wspólnego pliku użyj
tej samej ścieżki, najlepiej bezwzględnej:

```sh
dotnet src/Wydatki.Web/bin/Debug/net10.0/Wydatki.Web.dll --Expenses:DataPath /tmp/dom.json --urls http://127.0.0.1:5080
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json report 2026-12
```

Web odczytuje plik przy każdym żądaniu i szereguje własne zapisy. Nie uruchamiaj
równolegle zapisującej konsoli ani drugiej instancji web dla tego samego pliku;
blokada web działa tylko wewnątrz jednego procesu. Usunięcie kategorii usuwa jej
reguły i budżet, ale nie transakcje. Chronione są `Bez kategorii` i kurs `PLN=1`.
Reguły nadal działają w kolejności dodania. Formularze mają ochronę anty-CSRF.
To lokalna aplikacja bez logowania: nasłuchuj na `127.0.0.1`, nie udostępniaj jej
publicznie. Nieczytelny/uszkodzony plik danych daje komunikat i nie jest nadpisywany.

## Wspólne zakupy i rozliczenie domowników

W `/Settings#residents` dodaj domowników. Nazwy ignorują wielkość liter;
ponowne dodanie tej samej osoby niczego nie zmienia. Nazwa nie może zawierać
`;` ani `=`. W `/Transactions` zaznacz jeden lub wiele wydatków, wybierz
płatnika i zapisz podział. Możesz zastąpić wcześniejsze przypisanie.

- Pusty podział oznacza wszystkich **obecnych w chwili przypisania** domowników
  z wagą 1. Dodanie nowej osoby nie zmienia wcześniejszych zakupów.
- `Anna;Bartek` dzieli zakup po równo między wskazane osoby;
  `Anna=2;Bartek=1` oznacza proporcję 2:1. Wagi są dodatnimi liczbami dziesiętnymi,
  również z polskim przecinkiem. Płatnik nie musi uczestniczyć w podziale.
- Cała zaznaczona grupa dostaje tego samego płatnika i podział. Błąd w dowolnej
  pozycji lub wadze nie zapisuje żadnej zmiany. Zwykłych wpływów i zer nie przypisujemy;
  dodatnie transakcje oznaczone jako zwrot można przypisać tak samo jak zakupy.
- `/Settlement?month=2026-12` pokazuje, ile każdy zapłacił, ile powinien zapłacić,
  saldo i najmniejszą możliwą liczbę przelewów w PLN. Dodatnie saldo oznacza
  należność, ujemne — zobowiązanie. Jest to plan, nie wykonanie przelewów.
- Nieprzypisane wydatki są pomijane. Ostrzeżenie pokazuje ich liczbę, sumę w PLN
  i link do listy do uzupełnienia. Import CSV pozostawia przypisania puste.
  Stary JSON wczytuje się bez migracji ręcznej; jego transakcje też można uzupełnić.
- Kursy pochodzą z ustawień i wpływają na historyczne rozliczenia. Brak kursu,
  także dla pomijanego zakupu, daje błąd zamiast zaniżonej sumy lub częściowych sald.
- W rozliczeniu każdy zakup po przeliczeniu zaokrąglamy do groszy (połówki w górę),
  następnie rozdzielamy proporcjonalnie. Udziały obcinamy do groszy, a wszystkie
  pozostałe grosze doliczamy do udziału płatnika, także gdy nie uczestniczy
  w podziale. Kolejność dodania domowników i kolejność wag nie mają znaczenia.
  Suma udziałów zawsze odpowiada zapłaconej kwocie. Dotychczasowy
  raport kategorii zachowuje własne zaokrąglanie sum kategorii.

Te same operacje w konsoli (zbudowany program, z katalogu repozytorium):

```sh
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json resident Anna
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json resident Bartek
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json residents
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json import examples/bank.csv
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json transactions 2026-12
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json assign 1,2 Anna "Anna=2;Bartek=1"
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll --data /tmp/dom.json settle 2026-12
```

Numery transakcji są pozycjami od 1 w pełnej liście danych, nie numerami wierszy
po filtrowaniu; kolejne importy je zachowują, również dla identycznych zakupów.
`assign 1,2 Anna` ustawia równy podział między wszystkich domowników.
`residents` i `transactions` służą do wyświetlania, `resident` do dodawania.
Domowników nie usuwamy, żeby nie unieważniać dawnych przypisań. Minimalizacja
przelewów jest dokładna (przeszukiwanie z pamięcią wyników, nie algorytm zachłanny)
i przeznaczona dla małej grupy domowników; przy bardzo dużej grupie może być kosztowna.

## Wymagania i uruchomienie

Projekt celuje w **.NET 10**, zgodnie z dopuszczeniem w opisie środowiska zadania:
dostępny jest wyłącznie SDK i runtime .NET 10. W tym środowisku testy projektu
celującego w pierwotnie proponowany .NET 8 nie mogłyby się uruchomić.

```sh
dotnet build Wydatki.slnx
dotnet test Wydatki.slnx --no-build
dotnet run --project src/Wydatki -- help
```

Przykładowy przebieg (polecenia uruchamiaj z katalogu repozytorium):

```sh
dotnet run --project src/Wydatki -- category Jedzenie
dotnet run --project src/Wydatki -- rule biedronka Jedzenie
dotnet run --project src/Wydatki -- budget Jedzenie 20,00
dotnet run --project src/Wydatki -- rate EUR 4,50
dotnet run --project src/Wydatki -- import examples/bank.csv
dotnet run --project src/Wydatki -- report 2026-12
dotnet run --project src/Wydatki -- export kopia.json
```

Domyślny plik to `wydatki.json` w bieżącym katalogu. Inny wybierzesz opcją
`--data`, **przed** poleceniem:

```sh
dotnet run --project src/Wydatki -- --data dane/dom.json report 2026-12
dotnet run --project src/Wydatki -- rule "stacja paliw" Transport
```

## Format CSV i błędy

- Nagłówek jest obowiązkowy: `data;kwota;waluta;opis` lub `data,kwota,waluta,opis`.
  Kolejność kolumn można zmieniać; wielkość liter i otaczające spacje nie mają znaczenia.
- Zalecane kodowanie: UTF-8, również z BOM. Daty: `yyyy-MM-dd` lub `dd.MM.yyyy`.
- Kwoty: np. `-12,50`, `500,00`, również z kropką dziesiętną i spacjami tysięcy.
  Przy separatorze przecinkowym kwota z przecinkiem musi być w cudzysłowach.
- Waluta: trzyliterowy kod, np. `PLN`; opis nie może być pusty.
- Pola z separatorem ujmuj w cudzysłowy; cudzysłów wewnątrz pola zapisuj jako `""`.
  Każda transakcja musi zajmować jeden fizyczny wiersz (bez wielowierszowych opisów).
- Puste wiersze są pomijane. Błędne wiersze są wypisywane na stderr z numerem
  fizycznego wiersza (nagłówek to 1); pozostałe transakcje są importowane.
  Błędny nagłówek, nieczytelny plik lub błędne kodowanie przerywają import bez zapisu.

Przykład z przecinkiem:

```csv
data,kwota,waluta,opis
2026-12-15,"-12,50",PLN,"Biedronka, pieczywo"
```

## Duplikaty

Zgodnie z ustaleniami identyczność oznacza **identyczną zawartość całego pliku**
(SHA-256 bajtów), nie klucz data + kwota + waluta + opis. Ponowny import tych
samych bajtów jest pomijany, również po zmianie nazwy pliku i ponownym uruchomieniu.
Pierwszy import zachowuje wszystkie identyczne transakcje w pliku. Różne pliki
z nakładającymi się transakcjami zachowują wszystkie wiersze, nawet gdy powoduje
to ponowne doliczenie wydatku. Zmiana zawartości, BOM lub zakończeń linii oznacza
nowy plik. Częściowo poprawny import też jest zapamiętywany; poprawiony plik
zostanie potraktowany jako nowy, więc może powtórnie dodać poprawne wcześniej wiersze.

## Kategorie, raporty, budżety i kursy

- Kwoty ujemne są wydatkami; raport pokazuje ich dodatnią wartość pomniejszoną
  o dodatnie kwoty oznaczone jako zwroty. Zwykłe wpływy i zero pozostają
  w danych/eksporcie, ale nie w raporcie.
- Reguła dopasowuje fragment opisu bez rozróżniania wielkości liter.
  Pierwsza pasująca reguła wygrywa; bez dopasowania używana jest `Bez kategorii`.
  Reguły działają w czasie raportowania, także dla dawnych importów.
  `rule` i `budget` automatycznie tworzą kategorię; nazwy kategorii ignorują wielkość liter.
- Budżet dotyczy każdego miesiąca osobno, w PLN. `report` wypisuje `UWAGA`
  przy przekroczeniu (nie przy równości) oraz pokazuje kategorie z budżetem bez wydatków.
  Kolejne `budget` dla tej samej kategorii zastępuje poprzedni limit.
- Raport webowy pokazuje przy kategoriach z budżetem proporcjonalny pasek i procent,
  a pod tabelą „Budżety przekroczone: X z Y” (Y obejmuje wszystkie kategorie z budżetem).
  Poniżej 80% pasek jest zielony, od 80% do 100% włącznie żółty, powyżej 100% czerwony
  i pełny. Procent pozostaje rzeczywisty, zaokrąglony do liczby całkowitej (połówki w górę);
  kolor i szerokość używają wartości przed zaokrągleniem. Konsola `report` również pokazuje procent.
  Dla zerowego budżetu procent jest nieokreślony: „— (budżet 0 PLN)”; pasek jest pusty
  i zielony bez wydatków, pełny i czerwony przy wydatkach. Kategorie bez budżetu nie mają paska.
- Prezentację wykorzystania budżetu realizuje wzorzec Adapter: `BudgetUsageAdapter`
  opakowuje `CategoryTotal` i udostępnia procent, etykietę, kolor oraz szerokość dla weba i CLI.
  Model kategorii zachowuje kwoty i informację o przekroczeniu, bez formatowania i kolorów.
  Próg żółtego koloru porównujemy dokładnie jako wydatek × 5 ≥ budżet × 4,
  używając wspólnej skali i `BigInteger`, bez zaokrąglania nawet skrajnie małych kwot.
  Szerokość paska ograniczamy do zakresu 0–100%, nie zmieniając rzeczywistego procentu;
  gdy procent jest nieokreślony (zerowy budżet), przekroczenie daje szerokość 100%, a jego brak 0%.
  Etykieta procentu używa wbudowanego `BigInteger`, więc także minimalny dodatni budżet
  (0,0000000000000000000000000001 PLN) nie powoduje przepełnienia ani obcięcia wyniku.
  Przy wydatku 1 PLN etykieta pokazuje 1000000000000000000000000000000%, a pasek jest pełny
  i czerwony. Właściwość `Percent` zwraca `null`, jeśli wynik nie mieści się w `decimal`;
  etykieta nadal pokazuje rzeczywisty procent zaokrąglony do liczby całkowitej.
- Kursy to PLN za jednostkę waluty: domyślnie PLN=1, EUR=4,50, USD=4,00, GBP=5,00.
  To przykładowe stałe, **nie aktualne kursy rynkowe**. Zmień je poleceniem `rate`
  lub w `exchangeRates` w pliku JSON. PLN musi mieć kurs 1; pozostałe kursy muszą być dodatnie.
  Zmiana kursu wpływa również na raporty historyczne. Brak kursu dla wydatku w danym
  miesiącu przerywa raport z komunikatem, zamiast zaniżać sumę.
- Kwoty są liczone jako `decimal`, sumowane per kategoria i dopiero wtedy
  zaokrąglane do groszy (połówki w górę); budżety porównuje się z tymi sumami.
- `export` zapisuje cały stan JSON, także konfigurację i historię importów.
  Eksport można później otworzyć przez `--data`. Zapis zastępuje wskazany plik
  poprzez plik tymczasowy; uszkodzony istniejący plik danych nie jest nadpisywany.
  Nie uruchamiaj równoległych procesów zapisujących ten sam plik.
- Kod zakończenia: 0 przy powodzeniu (również częściowym imporcie lub pominięciu
  identycznego pliku), 1 przy błędzie polecenia, danych lub pliku.

## Zwroty zakupów

Dodatnia transakcja z osobnym słowem `zwrot`, `zwrotu` lub `zwroty` w opisie (bez
rozróżniania wielkości liter, także np. `ALLEGRO (ZWROTU)`) automatycznie jest zwrotem.
Działa to również dla starych plików JSON, bez migracji i ponownego importu. `Bezzwrotny`,
pensja i przelew od znajomego nie są automatycznie zwrotami; kwoty zerowe i ujemne
nie są oznaczane jako zwrot.

Na liście `/Transactions` zwrot ma oznaczenie **Zwrot**. Przy dodatniej transakcji
przycisk „Oznacz zwrot” lub „Odznacz zwrot” zapisuje ręczną decyzję, która ma
pierwszeństwo przed opisem i pozostaje po ponownym otwarciu aplikacji oraz eksporcie.
JSON zapisuje ją w opcjonalnym polu `refundOverride` (`true` lub `false`);
brak pola albo `null` oznacza automatyczne rozpoznawanie. Równoważne polecenia konsoli:

```sh
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll transactions 2026-12
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll refund 2 on
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll refund 2 off
```

Zwrot odejmuje pełną kwotę w miesiącu swojej daty, po przeliczeniu na PLN, w kategorii
wyznaczonej istniejącymi regułami opisu (domyślnie `Bez kategorii`). Nie wiążemy go
z pierwotnym zakupem. Raport i wykorzystanie budżetu pokazują kwotę netto; może być
ujemna, wtedy pasek ma szerokość 0%, ale etykieta zachowuje ujemny procent.
Prognoza **pozostaje bez zmian: tylko planowane cykle**, bez zwrotów bankowych.

Zwrot można przypisać domownikom i znaleźć filtrem nieprzypisanych wydatków.
Pomniejsza kwoty zapłacone przez wskazanego płatnika oraz należne według podziału
samego zwrotu. Zaokrąglenie podziału odwraca podział zakupu, włącznie z resztą groszy
przypadającą płatnikowi. Nieprzypisane zwroty są pomijane w rozliczeniu i ujęte
w ostrzeżeniu z ujemną kwotą. Odznaczenie zwrotu zachowuje jego przypisanie, lecz
wyłącza transakcję z wydatków i rozliczenia; ponowne oznaczenie je przywraca.

## Wydatki cykliczne

W `/Settings#recurring` dodaj nazwę, **dodatnią** kwotę, walutę, kategorię,
cykl miesięczny albo roczny i datę początku. Zakończenie wymaga daty (włącznie),
nie wcześniejszej niż początek. Zakończone cykle pozostają na liście i zachowują
historię. Dzień płatności wynika zawsze z daty początku: 31 stycznia daje ostatni
dzień lutego i 31 marca; roczny cykl od 29 lutego daje 28 lutego poza latami przestępnymi.

Raport i lista transakcji generują wystąpienia na żądanie, także dla przyszłych
miesięcy, oznaczając je jako „Cykliczny”. Nie zapisują ich jako transakcji bankowych,
więc powtórne otwarcie raportu nie powiela danych. Kategoria cyklu ma pierwszeństwo
przed regułami; usunięcie kategorii przenosi cykle do `Bez kategorii`.
Przy imporcie CSV płatność o tej samej kwocie, walucie i opisie co wystąpienie
cyklu z tego miesiąca pokrywa ten cykl: raport i lista pokazują wyłącznie
oznaczoną transakcję bankową zamiast dodatkowego wirtualnego wydatku. Opis jest
porównywany w całości, bez rozróżniania wielkości liter i po obcięciu skrajnych
spacji; dzień płatności może być inny, ale miesiąc i rok muszą pasować.
Jedno wystąpienie pokrywa tylko jedna płatność, także przy kolejnych importach;
gdy pasuje kilka cykli, wybierany jest pierwszy dodany. Nie dopasowujemy wstecz
wcześniejszych importów po dodaniu cyklu. Prognoza nadal obejmuje pełne planowane
cykle, niezależnie od importu. Wirtualnych wystąpień nie przypisujemy domownikom
ani nie wliczamy do ich rozliczenia; pokryte importem transakcje można przypisać.
Filtr „Tylko nieprzypisane wydatki” pokazuje wyłącznie zapisane transakcje,
które można przypisać domownikom, nie wirtualne wystąpienia cykli.
Po skróceniu cyklu poza miesiąc dopasowanej płatności jej oznaczenie i kategoria
cyklu przestają obowiązywać w widokach; transakcja bankowa pozostaje zwykłym wydatkiem
z kategorią wynikającą z reguł. Powiązanie pozostaje w JSON, więc ponowne wydłużenie
cyklu przywraca oznaczenie bez podwójnego naliczenia płatności.

`/Forecast` pokazuje sumę **samych cykli** na miesiąc po miesiącu odniesienia
(domyślnie obecnym), w PLN według skonfigurowanych kursów, oraz przekroczone budżety.
Brak kursu blokuje pełny raport lub prognozę z komunikatem zamiast zaniżonej sumy.
Stary JSON wczytuje się bez ręcznej migracji; eksport obejmuje również cykle.

Odpowiedniki konsolowe (po zbudowaniu, z katalogu repozytorium):

```sh
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll recurring-add Netflix 49,99 PLN Rozrywka monthly 2026-12-31
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll recurring-add Ubezpieczenie 600 PLN Dom yearly 2026-12-20
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll recurring-list
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll forecast 2026-12
dotnet src/Wydatki/bin/Debug/net10.0/Wydatki.dll recurring-end IDENTYFIKATOR_Z_LISTY 2027-01-31
```

## Testy

`tests/Wydatki.Tests` sprawdza oba separatory, polskie kwoty, cudzysłowy, numery
błędnych wierszy i kontynuowanie importu, identyczne i nakładające się pliki,
trwałość JSON, reguły, miesięczne sumy, konwersję walut, budżety, błędy konfiguracji
oraz pełny przebieg CLI z eksportem. Testy korzystają z izolowanych katalogów tymczasowych.
Testy webowe sprawdzają rzeczywiste żądania HTTP i renderowanie Razor: raporty,
filtry, upload (także duplikaty, błędy i limit rozmiaru), formularze, usuwanie,
ochronę anty-CSRF, konfigurację ścieżki i wspólny plik z CLI. Nowa logika ma też
testy usuwania, filtrowania i szeregowania zapisów.
