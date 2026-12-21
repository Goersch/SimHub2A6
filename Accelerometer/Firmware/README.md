# Autarker ESP32-S3-Datenlogger

Die Firmware erweitert das bestehende Profil **ESP32-S3 DevKitC-1 N16R8**
(16 MB Quad-Flash, 8 MB Octal-PSRAM). Alle vier ADXL345, ihre Register,
200 Hz je Sensor, ±16 g, Interrupts und die USB-Protokollversion bleiben
erhalten. Die vorhandene ODER-Gatterschaltung wird nicht verändert.

## Anschluss der microSD-Karte

Ein **3,3-V-kompatibles SPI-microSD-Modul** verwenden; keine 5-V-Signale.
Die tatsächliche Modulbeschaltung und zusätzliche Verbraucher auf dem Board
sind vor dem Anschließen zu prüfen. Ausreichende 3,3-V-Versorgung, gemeinsame
Masse und kurze Leitungen sind besonders bei gleichzeitigem WLAN wichtig.

| microSD-Modul | ESP32-S3 | Einstellung `[sd]` |
| --- | --- | --- |
| VCC | 3V3 | — |
| GND | GND | — |
| CLK / SCK | GPIO 2 | `sck` |
| DI / MOSI | GPIO 42 | `mosi` |
| DO / MISO | GPIO 1 | `miso` |
| CS | GPIO 41, direkt | `cs` |

Die SD-Karte nutzt **HSPI**, die Sensoren weiterhin **FSPI** auf
SCK 12, MISO 13, MOSI 11. CS der Sensoren: 4/6/15/17;
INT1: 5/7/16/18. SD-CS geht nicht durch ein ODER-Gatter.
SD-SPI nutzt 1 MHz für Datentransfers. Die Arduino-SD-Bibliothek initialisiert
die Karte zunächst mit 400 kHz. Der niedrige Datentakt dient als Gegencheck
bei problematischen Leitungen; er behebt keine falsche Versorgung oder Verdrahtung.

Alle vier SD-GPIOs und der Takt stehen in
[BoardConfig.h](Accelerometer/BoardConfig.h). Es handelt sich um
**Build-Einstellungen**, nicht um eine Datei auf der SD-Karte. Nach Änderungen
neu kompilieren und übertragen. Andere Boardvarianten benötigen ein geprüftes
Boardprofil; deren Verdrahtung wird nicht automatisch erkannt.

**FAT32**, mindestens mit einer 32-GB-Karte testen. FAT12, FAT16 und exFAT
werden abgelehnt; die Firmware formatiert keine Karte. Standardmäßig gibt es
keine weitere FAT-Partition im Firmwarebetrieb; die Prüfung nutzt deshalb
FatFs-Laufwerk `0:`. Bei später zusätzlich gemounteten FAT-Volumes muss diese
Zuordnung angepasst werden. Karten vor dem Start einsetzen oder bei gestoppter
Aufnahme über „SD-Karte erneut erkennen“ mounten. Diese Aktion ist während
Aufnahmen und Downloads gesperrt. Keine Karte im laufenden Schreibbetrieb ziehen.

## Kompilieren und starten

Verwendet werden ausschließlich Komponenten des installierten
**Arduino-ESP32 3.3.12**: WiFi, DNSServer, SPI, SD/FatFs und der ESP-IDF
HTTP-Server mit asynchronen Downloads. Zusätzliche Arduino-Bibliotheken sind
nicht erforderlich. Geprüft mit Arduino CLI 1.5.1.

Die großen Aufnahme- und Laufzeitlog-Warteschlangen liegen im PSRAM des
N16R8-Profils. So bleibt der interne RAM für WLAN und den Webserver frei;
der PSRAM muss beim Kompilieren wie unten angegeben aktiviert sein.

Im Repository-Hauptverzeichnis:

Vor dem ersten Firmware-Build die leere Vorlage
`Accelerometer/Firmware/Accelerometer/WifiSecrets.example.h` nach
`Accelerometer/Firmware/Accelerometer/WifiSecrets.h` kopieren. In der lokalen
Datei `WIFI_AP_PASSWORD` auf ein eigenes Passwort mit 8–63 Bytes setzen.
Eine fehlende Datei oder ein leeres/zu langes/zu kurzes Passwort verhindert
das Kompilieren; es gibt kein eingebautes Ersatzpasswort. Änderungen an dieser
Datei werden erst nach erneutem Firmware-Build und Upload auf dem ESP wirksam.

`WifiSecrets.h` wird durch `.gitignore` vom normalen Commit/Push ausgeschlossen.
Nur die leere Vorlage gehört ins Repository. Die lokale Datei enthält Klartext
und darf nicht separat geteilt oder mit `git add -f` hinzugefügt werden.
Auch kompilierte Firmware und Build-Ausgaben können das Passwort enthalten;
die Standard-Buildverzeichnisse sind deshalb ebenfalls ignoriert. Für andere
Buildpfade selbst auf den Ausschluss achten. Dies schützt vor versehentlicher
Veröffentlichung, nicht vor dem Auslesen der Firmware auf dem Gerät.
Bereits früher veröffentlichte Passwörter bleiben in der Git-Historie und
sollten durch ein neues Passwort ersetzt werden.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/build.ps1
```

Alternativer CLI-Pfad: `-Cli C:/Pfad/arduino-cli.exe`. Das Buildskript erzeugt
`WebAssets.generated.h` aus WebUi.html und **`INI/Language.ini`, Sektion
`[AccelerometerWeb]`**. Diese generierte Datei ist für direkte Arduino-IDE-Builds
eingecheckt;
vor einem direkten CLI-/IDE-Build nach Konfigurations- oder Sprachänderungen:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Prepare-Firmware.ps1
```

`-Check` prüft die Aktualität ohne Änderungen. Die C#-Funktion **Tools / Firmware**
führt die Generierung automatisch vor dem Kompilieren aus. Das bestehende
Profil bleibt:

```text
esp32:esp32:esp32s3:FlashSize=16M,FlashMode=qio,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,CDCOnBoot=cdc,USBMode=hwcdc
```

Für einen USB/UART-Adapter `CDCOnBoot=default` verwenden. Der Build allein
überträgt nichts. Upload wie bisher über die C#-Anwendung oder explizit mit
`arduino-cli upload --fqbn ... --port COM... --input-dir ...`.

Nach dem Einschalten WLAN **Accelerometer** und das lokal in
`WifiSecrets.h` gesetzte Passwort wählen.
DHCP vergibt Adressen im Netz `192.168.4.0/24`; bis zu vier WLAN-Clients können
verbunden sein. Die Bedienoberfläche liegt unter **http://192.168.4.1/**.
Ein Router, PC, Internet, NTP oder externe RTC sind nicht erforderlich.

Die Startseite beginnt direkt mit den Bedienbuttons und Messdiagrammen.
„Status und Informationen“ öffnet `/status` mit Titel, Browserhinweis,
ESP32-Systemzeit, SD-/Aufnahmestatus und Verlustzählern. Über
„Zur Messwertoberfläche“ geht es zurück. Der Seitenwechsel unterbricht keine
SD-Aufnahme.

Wildcard-DNS und HTTP-Weiterleitungen bedienen die üblichen
`hotspot-detect.html`-, `generate_204`- und `connecttest`/`ncsi`-Proben
sowie unbekannte HTTP-Pfade. Das automatische Öffnen hängt vom Client ab.
Bei „WLAN ohne Internet“ die Verbindung beibehalten. HTTPS-Adressen können nicht
transparent umgeleitet werden. Der Browser-Link nutzt ein neues Browserfenster;
Bleibt das WLAN-Anmeldefenster geöffnet, die IP manuell im Browser eingeben.
Sämtliche HTML-, CSS-, JavaScript- und Sprachressourcen liegen im Flash.

Die vier Diagramme heißen Port 1 bis Port 4 und zeigen X/Y/Z in m/s². Automatische oder symmetrische manuelle
Y-Skalierung und 1/5/10/30/60 Sekunden sind einstellbar. Pausieren friert die
Darstellung ein; Erfassung und Aufnahme laufen weiter. Ohne erkannten Sensor
sind die Schaltflächen zum Pausieren der Live-Anzeige und zum Nullen deaktiviert.
Die Live-Übertragung hat
einen eigenen Ringpuffer von 512 Sensorabtastungen; ein langsamer Browser darf
Live-Punkte verlieren. Solche Übertragungslücken werden separat angezeigt und
beeinflussen die SD-Aufnahme nicht. Bis zu zwei Downloads können parallel laufen.
Die Dateiliste ist auf 32 Einträge pro Seite begrenzt.

Beim Öffnen übernimmt der ESP die Clientzeit mittels `Date.now()` und
`settimeofday()`, sofern noch keine Synchronisierung vorliegt. Der Zeitknopf
kann sie später korrigieren. Intern gilt UTC, die Anzeige verwendet die lokale
Clientzeitzone. Vor dem Zeitabgleich erscheint ein eindeutiger Hinweis.
Die Webanzeige übernimmt nur den zuletzt vom ESP gemeldeten Zeitwert und
rechnet ihn im Browser nicht weiter. Bei einer fehlgeschlagenen Statusabfrage
oder nach mehr als drei Sekunden ohne neuen Zeitwert erscheint stattdessen
ein Hinweis, dass die ESP-Zeit nicht verfügbar ist.
Dateinamen verwenden UTC. Monotone Mikrosekunden aus `esp_timer_get_time()`
bleiben von jeder Kalenderzeitkorrektur unberührt. Die Anzeige ist keine
Garantie für eine physikalische Genauigkeit von einer Mikrosekunde.

## USB-Vorrang

Nach dem Start wartet der WLAN-Task zunächst 2,5 Sekunden, damit die C#-App
den USB-Handshake vor dem Einschalten des Funkmoduls durchführen kann.
Eine gültige Protokollanfrage der bestehenden C#-App aktiviert USB-Vorrang:
Eine SD-Aufnahme endet geordnet, Downloads brechen ab, HTTP, DNS und WLAN-AP
werden abgeschaltet. Die bestehende USB-Erfassung läuft weiter. Ein lediglich
angestecktes USB-Stromkabel oder ein serielles Terminal deaktiviert das WLAN nicht.
Ohne laufende SD-Aufnahme löst der Zeitabgleich keinen SD-Abschluss und keine
Speicherabfrage mehr aus; während USB-Vorrang pausieren die SD-Kartenproben.

Meldet die serielle Ausgabe `Brownout detector was triggered`, hat der ESP
einen Versorgungsspannungseinbruch erkannt. USB-Kabel, Spannungsversorgung
und Versorgung des SD-Moduls prüfen. Die Startverzögerung ersetzt keine stabile
Versorgung; die Brownout-Erkennung bleibt eingeschaltet.

Ein reguläres C#-Disconnect sendet `Stop` und gibt den AP sofort wieder frei.
Bei abruptem App-Abbruch oder Abziehen ohne `Stop` gilt der letzte USB-Zeitanker
plus zehn Sekunden als Timeout: mit den Standard-PC-Einstellungen etwa
100 Sekunden nach dem letzten Zeitabgleich, maximal 910 Sekunden bei größter
konfigurierter Lease. Während eines Downloads kann die Abschaltung zusätzlich
bis zum zweisekündigen Socket-Timeout dauern. Eine frühere SD-Aufnahme startet
nach der Rückkehr zum AP nicht selbstständig neu.

## CSV und Fehlerverhalten

Aufnahmen benötigen mindestens einen erkannten Sensor an einem beliebigen Port.
Die beim Start erkannten Sensoren werden für diese Aufnahme festgehalten.
Fällt einer davon aus, endet die Aufnahme geordnet; anschließend kann mit den
verbleibenden Sensoren eine neue Aufnahme gestartet werden.
Ohne SD-Karte funktionieren Messwerterfassung und Weboberfläche ebenfalls.
Die Webeinstellungen verwenden dann die Firmware-Standardwerte; ohne Karte
können Änderungen daran nicht gespeichert werden.
Der Sperrgrund für den Aufnahmestart steht direkt unter den Bedienelementen.
Die Dateiverwaltung öffnet sich als eigene Seite `/files` und zeigt auch eine
leere Dateiliste oder Ladefehler ausdrücklich an. „Back“ führt zur Messwertseite
zurück. Der Seitenwechsel unterbricht keine Aufnahme; die Dateiseite ruft keine
Live-Messwerte ab.

Bei jedem ESP-Start wird auf der SD-Karte unter `/logs/` eine separate,
eindeutig benannte Laufzeitdatei angelegt. Sie enthält nur wichtige Ereignisse
wie Boot, Kartenstatus, Sensorerkennung, Zeitabgleich, Aufnahmebeginn/-ende und
Fehler; einzelne Messwerte werden nicht protokolliert. Die Einträge werden
gepusht und vom SD-Schreibvorgang ohne Wartung der Mess-Sample-Queue geschrieben.
Im Dateimanager kann über „Folder“ zwischen den Messaufzeichnungen und
„Runtime logs“ gewechselt werden. Einzel- und Gruppendownloads sowie Löschen
funktionieren für beide Ordner; die gerade aktive Logdatei ist geschützt.
Die Webeinstellungen für Zeitbereich, automatische/manuelle Y-Achse,
Nullwertanzeige und X/Y/Z-Kanäle stehen in `/settings.ini` auf der SD-Karte
im Abschnitt `[Web]`. Änderungen werden gespeichert und beim nächsten Öffnen
der Messwertseite wieder geladen.
Die Firmware-Weboberfläche ist vollständig auf Englisch, einschließlich Status,
Fehlern und Bestätigungen. „Detect SD card again“ befindet sich auf der Statusseite.
Auch „Take Over Browser Time“ befindet sich auf der Statusseite. Die Messwertseite
zeigt die aktuelle ESP32-Systemzeit in lokaler Zeitzone direkt oberhalb der
Bedienelemente; ohne erfolgten Zeitabgleich erscheint „Time not synchronized“.

Checkboxen vor den Dateinamen wählen Dateien aus.
„Select files on this page“ wählt alle verfügbaren Dateien der aktuellen Seite
(höchstens 32). Beim Aktualisieren oder Seitenwechsel wird die Auswahl geleert.
„Delete selected“ bestätigt die konkrete Dateiliste einmalig und meldet anschließend
Erfolge und Fehlschläge. Aktive Aufnahmedateien sind nicht auswählbar.
„Download selected“ liefert die Auswahl als unkomprimiertes TAR-Archiv für den
gewählten Ordner (`recordings.tar` oder `logs.tar`).
Das Archiv wird mit konstantem RAM-Verbrauch in 4-KiB-Blöcken direkt vom ESP
gestreamt; der Browser muss die Aufzeichnungen nicht vollständig zwischenspeichern.
Auf dem PC kann das TAR mit üblichen Archivprogrammen entpackt werden.
Während des Downloads schützt die Firmware die ausgewählten Dateien vor Löschen
und erneutem Mounten der Karte. Netzwerk-/Lesefehler beenden die Übertragung
unvollständig, statt einen erfolgreichen vollständigen Download vorzutäuschen.

Dateien liegen unter `/recordings/`, zum Beispiel
`2026-12-14_19-30-00_s1_0.csv`. Ohne Zeitsynchronisierung enthalten die Namen
`unsynced`, eine zufällige Bootkennung und monotone Mikrosekunden. Vorhandene
Dateien werden niemals angehängt oder überschrieben. Vor 2 GiB wird in eine
weitere Datei mit eigener Kopfzeile gewechselt.

Der CSV-Kommentarheader enthält Magic `ACC4_RAW_CSV_V3`, Unix-Startzeit in
Mikrosekunden (0 bei fehlendem Abgleich), Synchronisationsstatus, Bootkennung,
Teilnummer, Sensor- und Achsenzahl, Reihenfolge, aktive Sensormaske
(`active_sensor_mask`, Bit 0 bis 3 entsprechen Port 1 bis 4), Abtastrate, Messbereich,
Skalierungsfaktoren, Einheit und monotonen Zeitursprung. Zahlen sind unabhängig
von der Client-Ländereinstellung mit Dezimalpunkt formatiert.

Jede Datenzeile beginnt mit `date_utc` (`DD.MM.YYYY`) und `time_utc`
(`HH:MM:SS:fff`, drei Millisekundenstellen). Beide Spalten werden aus dem
UTC-Startzeitanker und dem Zeitstempel des ersten aktiven Ports berechnet und
bleiben ohne Synchronisierung leer. Danach folgen `relative_us`, zwölf originale
vorzeichenbehaftete 16-Bit-Rohwerte in Port1/Port2/Port3/Port4- und X/Y/Z-
Reihenfolge, zusätzlich je Sensor `*_us` und `*_flags` sowie kumulative
Verlustzähler. Rohwerte werden nicht gerundet, genullt oder aus den USB-Floats
zurückgerechnet. Die Spalten aller vier
Ports bleiben erhalten; Werte, Zeitstempel und Flags fehlender Sensoren bleiben
leer (`missing_sensor_values=empty`), statt erfundene Nullwerte zu enthalten.
Umrechnung: `raw × 0.0039 g` oder `raw × 0.0039 × 9.80665 m/s²`.

Jede neue Aufnahme bestimmt pro aktivem Sensor und Achse einen eigenen festen
Nullpunkt aus dem arithmetischen Mittel der ersten zwei Sekunden. Das Fenster
beginnt mit der ersten Sensorabtastung dieser Aufnahme; die Abtastung genau an
der Zwei-Sekunden-Grenze gehört nicht mehr zum Mittelwert. Die Anfangsdaten werden
in der vorhandenen Aufnahmequeue gepuffert. Nach dem Abgleich werden auch diese
RAW-Daten zusammen mit ihren korrigierten Werten geschrieben.

Die zwölf zusätzlichen Spalten `*_zeroed_m_s2` enthalten
`(raw − Mittelwert) × 0.0039 × 9.80665`. Die ursprünglichen RAW-Spalten bleiben
unverändert. Kommentarzeilen `zero_mean_lsb_port_1` bis `zero_mean_lsb_port_4`
dokumentieren die Mittelwerte vor den Datenzeilen und in jeder neuen Teildatei.
Die CSV umfasst damit 35 Spalten. Wird vor Abschluss des Abgleichs gestoppt,
werden die RAW-Daten gespeichert und die korrigierten Felder bleiben ausdrücklich
leer; die Oberfläche meldet den unvollständigen Abgleich. Pufferüberläufe werden
wie bisher im Verlustzähler erfasst.

„Show zeroed values“ schaltet ausschließlich die Web-Diagramme um; die Aufzeichnung
enthält unabhängig von der Checkbox beide Varianten. Standardmäßig werden die
Originalwerte angezeigt. Bei gewählter Nullung bleiben Diagramme ohne gültigen
Nullpunkt während des Abgleichs leer. Liegt noch kein gültiger Nullpunkt vor,
startet das Einschalten der Checkbox automatisch einen Abgleich über die nächsten
zwei Sekunden, auch ohne Aufzeichnung und ohne eine Logdatei anzulegen. Erneutes
Umschalten startet einen laufenden Abgleich nicht neu und verwendet einen bereits
vorliegenden gültigen Nullpunkt weiter. Mindestens ein Sensor muss erkannt sein.
Der ESP liefert denselben festen Nullpunkt an alle Browser, auch
nach einem Seitenwechsel. Ein neuer Aufnahmestart verwirft den bisherigen Nullpunkt
und startet den Zwei-Sekunden-Abgleich erneut.

Die Sensoren laufen unabhängig: Eine Zeile kombiniert die jeweils nächste
Abtastung aus jedem aktiven Sensor-FIFO, **keine behauptete simultane Messung**.
Für präzise Vergleiche die individuellen `*_us` verwenden; `relative_us`
entspricht dem ersten aktiven Port in der Reihenfolge Port 1 bis 4.
Flag-Bit 1 kennzeichnet FIFO-Überlauf, Bit 2 geschätzte Zeitstempel.
Der Zeitpunkt wird wie bisher aus Data-Ready/FIFO hergeleitet.

Die Erfassung läuft auf Core 1 mit höherer Priorität und wartet weder auf
Netzwerk noch SD. Ein begrenzter RAM-Puffer für 2.048 Sensorabtastungen
(etwa 2,56 Sekunden bei vier Sensoren) entkoppelt den SD-Schreibtask auf Core 0.
Er gruppiert über je 64 zusätzliche FIFO-Plätze und schreibt in 8-KiB-Blöcken;
spätestens jede Sekunde wird auch ein Teilblock geschrieben und geflusht.
SD-Dateioperationen teilen sich einen Mutex; Downloads lesen nur jeweils
4 KiB darunter und geben ihn vor dem Netzwerksenden frei.

`lost_samples` zählt nicht in vollständigen CSV-Zeilen gespeicherte
Sensorabtastungen durch volle RAM-/Gruppierungspuffer und Restgruppen beim Stop.
Die abschließenden Kommentarzeilen enthalten auch die Stop-Verluste.
`fifo_flagged_samples` zählt mit Sensor-FIFO-Überlauf markierte Abtastungen;
die genaue Anzahl zuvor im ADXL verlorener Samples ist hardwarebedingt unbekannt.
Nach einem SD-Schreibfehler kann die Zahl tatsächlich ungespeicherter Werte
größer sein als der Pufferverlustzähler; der Fehler wird ausdrücklich angezeigt.

Bei voller Karte oder Schreibfehler endet die Aufnahme. Kartenentnahme wird
beim Schreiben bzw. durch eine zusätzliche Leseprobe alle fünf Sekunden erkannt.
Nach Kartenwechsel den Mount-Knopf verwenden. Downloads lesen keine vollständige
Datei in RAM. Aktive Aufnahmedateien sind für Download und Löschen gesperrt;
während Downloads werden Löschvorgänge abgelehnt. Die Oberfläche verlangt vor
dem Löschen eine Bestätigung direkt auf der Seite, sowohl bei einzelnen Dateien
als auch bei einer Auswahl. Sie verwendet keinen nativen Browserdialog und
funktioniert deshalb auch in WLAN-Anmeldefenstern, die `confirm()` unterdrücken.
Es werden nur flache, geprüfte CSV-Dateinamen
akzeptiert. Die HTTP-Bedienung ist für das lokale WPA2-AP-Netz gedacht.

Ein regulärer Stop leert den RAM-Puffer, flusht und schließt die Datei.
Ein Stromausfall kann RAM-/Controllerpuffer sowie FAT-Metadaten verlieren;
ein Flush ist keine Stromausfallsicherung. Stabile Versorgung und geordneter
Stop sind für wertvolle Messungen erforderlich.

## Testanleitung

Softwareprüfungen vom Repository-Hauptverzeichnis:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/build.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/Prepare-Firmware.ps1 -Check
powershell -NoProfile -ExecutionPolicy Bypass -File Accelerometer/Firmware/build.ps1
```

In einer Visual-Studio-Developer-Konsole die nativen Tests mit `/EHsc /std:c++14
/W4 /WX` kompilieren und ausführen: `Firmware/Tests/WireProtocolTests.cpp`
und `Firmware/Tests/LoggerFormatTests.cpp`. Zusätzlich prüft
`Firmware/Tests/ArchiveFormatTests.cpp` die Dateiauswahl, Pfadvalidierung,
TAR-Header, Größenlimits und Blockgrenzen. Ein optionales Argument ist der Pfad
eines Testarchivs mit Dateigrößen 0, 1, 511, 512 und 513 Bytes (jeweils ASCII `A`),
das mit einem unabhängigen TAR-Programm geöffnet werden kann.
Die Logger-Tests prüfen Int16-Grenzen, RAW- und genullte Spalten, fehlende
Sensoren und unvollständigen Abgleich sowie individuelle Zeitstempel, große
monotone Zeitursprünge, Puffergrenzen, verlustbehaftete Sensor-FIFO-Gruppierung,
die 2-GiB-Grenze und Pfadvalidierung.
`Firmware/Tests/ZeroingTests.cpp` prüft das Zwei-Sekunden-Fenster, unabhängige
Sensoren, große Zeitstempel, gebrochene Mittelwerte und Extremwerte.
Der optionale Sprachtest benötigt Node.js und verwendet das
tatsächlich generierte JavaScript mit veränderten Sprachwerten:

```powershell
node -e "import('./Accelerometer/Firmware/Tests/WebLanguageTests.mjs').then(m=>m.testWebLanguage(process.cwd())).then(console.log)"
```

Hardwareabnahme (noch am realen Aufbau durchzuführen):

1. Ohne SD und PC einschalten. AP, DHCP und vier Live-Diagramme prüfen.
   Verschiedene Mobil- und Desktopbrowser inklusive direktem IP-Aufruf testen;
   zwei bis vier Clients parallel verbinden. Fehlende Uhrzeit und SD prüfen.
2. FAT32-32-GB-Karte einsetzen, erkennen lassen, Zeitabgleich prüfen. Beim Bewegen
   jedes Sensors dessen X/Y/Z verfolgen; alle Zeitfenster und Y-Skalierungen testen.
3. Aufnahme starten, Anzeige pausieren und fortsetzen, Zeit während Aufnahme
   korrigieren. Aufnahme stoppen, CSV herunterladen: zwölf Integer-Rohwerte,
   individuelle monotone Zeitstempel und unveränderte Zeitbasis überprüfen.
4. Bei einer laufenden Aufnahme eine ältere große Datei auf zwei Clients
   herunterladen. Heap, Sensor-FIFO-Markierungen und Verlustzähler beobachten;
   aktive Dateien dürfen nicht heruntergeladen oder gelöscht werden.
5. Dateilöschung abbrechen, dann bestätigen. Speicheranzeige und Listenpagination
   mit mehr als 32 Dateien prüfen. Volle, fehlende, entfernte und fehlerhafte
   Karten sowie exFAT prüfen; Web/USB müssen bedienbar bleiben.
6. Aufnahme länger laufen lassen und CSV-Zeilenzahl mit 200 Hz vergleichen.
   Für Teilungstest auf einer Testkopie `SplitBytes` vorübergehend reduzieren;
   alle Teilheader und vollständige Zeilen prüfen. Produktion auf 2 GiB belassen.
7. Mit C# verbinden: AP verschwindet, SD-Datei schließt, bestehende USB-Charts
   und PC-Aufnahme funktionieren. Disconnect sowie abrupten Verbindungsverlust
   mit anschließender AP-Rückkehr prüfen. Beide USB-Buildprofile testen.
8. Stromausfall nur mit einer entbehrlichen Testkarte simulieren; Dateisystem
   anschließend am PC prüfen. Pufferverluste und beschädigte FAT sind möglich.

Buildgrößen und tatsächlich durchgeführte Softwareprüfungen werden im
Änderungsbericht angegeben. Kompilierung ersetzt keine elektrische Prüfung,
kein Captive-Portal-Test auf den Zielgeräten und keinen SD-Dauertest.
