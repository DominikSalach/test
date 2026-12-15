# Wydatki

Prosta aplikacja konsolowa w C# do domowych wydatków. Dane, kategorie, reguły,
miesięczne budżety, stałe kursy i historia importów są w jednym pliku JSON,
bez bazy danych. Aplikacja nie korzysta z zewnętrznych bibliotek ani usług;
projekt testowy używa xUnit.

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
- Kodowanie: UTF-8, również z BOM, lub Windows-1250 (gdy bajty nie są poprawnym UTF-8).
  Daty: `yyyy-MM-dd` lub `dd.MM.yyyy`.
- Kwoty: np. `-12,50`, `500,00`, również z kropką dziesiętną i spacjami tysięcy.
  Kropka może oddzielać trzycyfrowe grupy tysięcy przy przecinku dziesiętnym, np. `-1.234,56`.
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

- Wyłącznie kwoty ujemne są wydatkami; raport pokazuje ich dodatnią wartość.
  Kwoty dodatnie (wpływy) i zero pozostają w danych/eksporcie, ale nie w raporcie.
- Reguła dopasowuje fragment opisu bez rozróżniania wielkości liter.
  Pierwsza pasująca reguła wygrywa; bez dopasowania używana jest `Bez kategorii`.
  Reguły działają w czasie raportowania, także dla dawnych importów.
  `rule` i `budget` automatycznie tworzą kategorię; nazwy kategorii ignorują wielkość liter.
- Budżet dotyczy każdego miesiąca osobno, w PLN. `report` wypisuje `UWAGA`
  przy przekroczeniu (nie przy równości) oraz pokazuje kategorie z budżetem bez wydatków.
  Kolejne `budget` dla tej samej kategorii zastępuje poprzedni limit.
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

## Testy

`tests/Wydatki.Tests` sprawdza oba separatory, polskie kwoty, cudzysłowy, numery
błędnych wierszy i kontynuowanie importu, identyczne i nakładające się pliki,
trwałość JSON, reguły, miesięczne sumy, konwersję walut, budżety, błędy konfiguracji
oraz pełny przebieg CLI z eksportem. Testy korzystają z izolowanych katalogów tymczasowych.
