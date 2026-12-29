# Vier ADXL346 am ESP32-S3

Die Firmware unterstützt zusätzlich autonomen WLAN-/Webbetrieb und einen
microSD-Datenlogger. Anschluss, Build, Bedienung und Hardwaretests stehen in
[`Firmware/README.md`](Firmware/README.md).

Eigenständige Messanwendung für den **ESP32-S3 DevKitC-1 N16R8** mit
ESP32-Firmware und Windows-C#-Programm. Das Boardprofil ist auf 16 MB Quad-SPI-Flash
und 8 MB Octal-SPI-PSRAM eingestellt, entsprechend dem
[Espressif-Moduldatenblatt](https://www.espressif.com/sites/default/files/documentation/esp32-s3-wroom-1_wroom-1u_datasheet_en.pdf).
In der C#-App gilt für Anzeige und CSV-Export: **Port 1 = VL, Port 2 = VR,
Port 3 = HR, Port 4 = HL**, jeweils mit **X, Y, Z**.
Die Firmware-/Web-Zuordnung bleibt unverändert; die folgenden Anschlusstabellen
verwenden weiterhin die Firmwarebezeichnungen **VL, VR, HL, HR**.
Die Achsen entsprechen den auf den ADXL346-Modulen aufgedruckten Achsen;
eine Einbauorientierung, Vorzeichenkorrektur oder Kalibrierung wird nicht angenommen.

## Anschluss

Jeder Sensor hat seinen eigenen Sub-D-Anschluss. MISO wird parallel verteilt;
SCLK, CS, INT1 und die SDA-Leitung hinter dem 74HC32 sind pro Sensor getrennt.

| ESP32-S3 | Sub-D-Pin | ADXL346 | Sensor |
| --- | --- | --- | --- |
| 3V3 | 1 | VCC | alle |
| GND | 2, 4, 7 | GND | alle |
| GPIO 46 | 3 | SCI / SCL / SCLK | 1 / VL |
| GPIO 3 | 3 | SCI / SCL / SCLK | 2 / VR |
| GPIO 38 | 3 | SCI / SCL / SCLK | 3 / HL |
| GPIO 12 | 3 | SCI / SCL / SCLK | 4 / HR |
| 74HC32-Ausgang: GPIO 11 ODER CS des Sensors | 5 | SDA / SDI | je Sensor getrennt |
| GPIO 13 | 6 | SDO / MISO | alle |
| GPIO 8 | 8 | CS | VL |
| GPIO 10 | 9 | INT1 | VL |
| GPIO 7 | 8 | CS | VR |
| GPIO 9 | 9 | INT1 | VR |
| GPIO 16 | 8 | CS | HL |
| GPIO 21 | 9 | INT1 | HL |
| GPIO 4 | 8 | CS | HR |
| GPIO 47 | 9 | INT1 | HR |

GPIO 11 speist einen Eingang aller vier ODER-Gatter des 74HC32. Der andere
Eingang jedes Gatters erhält die jeweilige CS-Leitung; diese geht zusätzlich
direkt auf CS des zugehörigen ADXL346. Jeder Gatterausgang geht ausschließlich
auf SDA/SDI seines Sensors an Sub-D-Pin 5. Die vier Ausgänge werden nicht
miteinander verbunden.

```
GPIO 11 (MOSI) ----+---- OR ---- Sub-D 5 ---- ADXL346 SDA/SDI
                  |     |
                  |    CS_i --- Sub-D 8 ---- ADXL346 CS
                  +---- zu den MOSI-Eingängen der drei weiteren OR-Gatter
```

Für den ausgewählten Sensor gilt `CS_i = LOW`, also `SDA_i = MOSI`.
Für die anderen Sensoren gilt `CS_i = HIGH`, also `SDA_i = HIGH`.
Die Firmware verwendet deshalb normales SPI ohne Softwareinvertierung oder
Bit-Banging. Die Bezeichnung SCI wird hier als SCL/SCLK, also SPI-Takt, behandelt.

Versorgung und Signale einschließlich 74HC32 verwenden 3,3 V. Die Zuordnung steht zentral in
[`Firmware/Accelerometer/BoardConfig.h`](Firmware/Accelerometer/BoardConfig.h).
Ein FSPI-Controller: 1 MHz, Mode 3, vieradrig. Die GPIO-Matrix verbindet den
Takt vor jeder Transaktion ausschließlich mit dem ausgewählten Kanal; die
anderen SCLK-Leitungen bleiben HIGH. Die vier SCLK-Leitungen nicht verbinden.
GPIO46 ist beim ESP32-S3 ausgangsfähig. GPIO46 und GPIO3 sind Strapping-Pins:
Die Sensoreingänge müssen sie während Reset hochohmig belassen; insbesondere
kein externer Pull-up an GPIO46, damit der Downloadmodus weiterhin startet.
GPIO3 beeinflusst abhängig von den eFuses die JTAG-Auswahl. Die Firmware
initialisiert diese Pins erst nach dem Booten. GPIO33–37 bleiben für die
Octal-PSRAM reserviert, GPIO19/20 für natives USB.
Siehe [ESP32-S3-Datenblatt, Pin- und Boot-Konfiguration](https://documentation.espressif.com/esp32_s3_datasheet_en.pdf).
Beim [DevKitC-1 v1.1](https://docs.espressif.com/projects/esp-dev-kits/en/latest/esp32s3/esp32-s3-devkitc-1/user_guide_v1.1.html)
liegt außerdem der Eingang der RGB-LED auf GPIO38 (ursprüngliche Revision:
GPIO48). Bei v1.1 kann die LED auf den Sensortakt reagieren; GPIO38 darf
nicht gleichzeitig durch eine LED-Ansteuerung umkonfiguriert werden.
Die Firmware prüft die Geräte-ID
`0xE6` (ADXL346) sowie `0xE5` (ADXL345) und meldet erkannte Sensoren an den PC. Nicht erkannte Sensoren liefern
keine erfundenen Messwerte; ihre Charts bleiben leer. Nach einer Korrektur der
Sensorverkabelung den ESP32 neu starten und im Programm neu verbinden.

## C#-Programm bauen und starten

Windows x64 mit .NET Framework 4.8 genügt. Der Skript-Build benötigt weder
NuGet noch Python und ersetzt keine Binärdateien der bestehenden SimRig-Anwendung.
Im Repository-Hauptverzeichnis ausführen:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Accelerometer\build.ps1
.\Accelerometer\bin\Accelerometer.exe
```

Das Programm findet `INI/Accelerometer.ini` und `INI/Language.ini` über die
übergeordneten Verzeichnisse. Fehlt die lokale `Accelerometer.ini`, wird sie beim
Start aus `INI/Templates/Accelerometer.template.ini` kopiert. Die Suche erkennt
auch eine Installation, die nur die Vorlage enthält. Vorhandene Einstellungen
bleiben erhalten; nur die Vorlage wird versioniert. Der COM-Port ist in der
Vorlage leer und wird vor Ort im Programm ausgewählt. Alternativ:

```powershell
.\Accelerometer\bin\Accelerometer.exe --root H:\SimHub2SimRig
```

Zusammen gehören `Accelerometer.exe`, `Accelerometer.exe.config` und
`SimHub2SimRig.Shared.dll` aus `Accelerometer/bin/`. Die C#-Projektdatei liegt
unter `Accelerometer/CSharp/Accelerometer.csproj`.

## Firmware manuell übersetzen und übertragen

Benötigt werden Arduino CLI und das Espressif-Boardpaket `esp32:esp32`.
Die vorhandene Installation wurde mit **Arduino CLI 1.5.1** und
**Arduino-ESP32 3.3.12** geprüft. Für eine neue Installation gelten die
[Arduino-CLI-Anleitung](https://docs.arduino.cc/arduino-cli/getting-started/)
und die [Espressif-Installationsanleitung](https://docs.espressif.com/projects/arduino-esp32/en/latest/installing.html).

1. ESP32-S3 anschließen, **Tools / Firmware** öffnen und dort seinen COM-Port auswählen.
2. Unter **Arduino CLI** den Pfad zur `arduino-cli.exe` prüfen. Das Programm
   sucht sie zunächst im PATH und danach in der benutzerspezifischen Arduino-IDE-Installation.
3. Unter **Board (FQBN)** das zum Board und USB-Anschluss passende Profil wählen.
   Vorgabe für N16R8 am nativen USB-Anschluss:
   `esp32:esp32:esp32s3:FlashSize=16M,FlashMode=qio,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,CDCOnBoot=cdc,USBMode=hwcdc`.
   Bei einem USB/UART-Adapter nur `CDCOnBoot=cdc` durch `CDCOnBoot=default`
   ersetzen. Flash- und PSRAM-Einstellungen bleiben unverändert.
4. **Compile and upload firmware** klicken. Das Programm trennt eine bestehende
   Messverbindung, übersetzt den Sketch und überträgt ihn anschließend auf den
   gewählten Port. Bei einem Übersetzungsfehler erfolgt keine Übertragung.
5. Nach erfolgreicher Übertragung Ports aktualisieren, den gegebenenfalls neu
   nummerierten Port auswählen und **Connect** klicken. Falls das Board es für
   den ersten Upload benötigt, seinen BOOT-/Reset-Ablauf verwenden.

Der Knopf ist der einzige Auslöser einer Firmwareübertragung. Programmstart,
Portauswahl und **Connect** bauen oder übertragen keine Firmware. Arduino CLI
und Boardpakete werden nicht durch die Anwendung installiert. Compiler- und
Upload-Ausgaben erscheinen im Firmware-Fenster. Die CLI verwendet `compile` und
danach `upload --input-dir` mit demselben Buildverzeichnis.

## Messbetrieb und Zeitbezug

- **800 Hz je Sensor**, ±16 g, Full Resolution. Werte in **m/s²**, einschließlich
  Erdbeschleunigung. Nominale Umrechnung: `Rohwert × 0,0039 × 9,80665`.
- Jeder Sensor mittelt beim Start bzw. nach erneuter Erkennung zunächst **800
  Ruhewerte (eine Sekunde)**. Währenddessen müssen alle Sensoren stillstehen;
  Messdaten werden erst danach übertragen und gespeichert.
- Anschließend schätzt ein **Tiefpass erster Ordnung** je Achse und Sensor
  kontinuierlich den Schwerkraftvektor. Vorgabe: **1 Hz**, in der Weboberfläche
  auf **1 bis 399 Hz** einstellbar. Der Filterfaktor lautet
  `1 − exp(−2π × Grenzfrequenz × tatsächliches Abtastintervall)`.
  Die dynamische Beschleunigung ist **Rohbeschleunigung minus Schwerkraftschätzung**.
  Sie konvergiert bei jeder ruhenden Orientierung gegen 0 m/s²; Rohwerte bleiben erhalten.
- Die drei Achsen-Neigungswinkel in Grad werden aus dem Schwerkraftvektor
  berechnet: `atan2(Achse, sqrt(Quadratsumme der beiden anderen Achsen))`.
  Sie sind keine Eulerwinkel; absolute Gierwinkel sind nicht bestimmbar.
  Ohne Gyroskop lassen sich Neigung und Bewegung nicht vollständig trennen:
  Langsame bzw. dauerhafte Beschleunigungen gehen in die Schwerkraftschätzung ein.
- Der eingestellte Aufnahmezyklus wählt jeden x-ten fertig verarbeiteten Wert
  für SD und USB aus. Filter und Web-Live-Anzeige laufen immer mit 800 Hz.
  Neue Einstellungen verwenden Zyklus **3**; bereits gespeicherte Werte bleiben erhalten.
  USB-Profil 4 erfordert die gemeinsam aktualisierte C#-App. Die Checkbox
  für dynamische Beschleunigung ist standardmäßig aktiv; ausgeschaltet zeigt sie Rohwerte.
- Die vier ADXL346 laufen unabhängig. INT1 erfasst den Data-Ready-Zeitpunkt auf
  der monotonen ESP-Uhr. Die vier Sensoren sind dadurch zeitlich vergleichbar,
  werden aber nicht durch einen gemeinsamen Hardwaretakt gleichzeitig abgetastet.
- Der 32-Einträge-FIFO jedes ADXL346 fängt kurze Verzögerungen ab. Bei mehreren
  FIFO-Einträgen werden weitere Zeitpunkte mit dem nominalen Sensorintervall
  rekonstruiert. Solche Zeitstempel sind als `TimestampEstimated` markiert.
  Ein FIFO-Überlauf wird separat markiert; seine genaue Zahl verlorener Werte
  lässt sich aus dem Sensor nicht rekonstruieren.
- Ein eigener FreeRTOS-Task erfasst Sensoren; ein PSRAM-Puffer für 8.192 Messungen (Fallback: 1.024 im internen RAM)
  entkoppelt ihn von der seriellen Ausgabe. Daten kommen in Blöcken mit bis zu
  32 Messungen, bei vier Sensoren und Aufnahmezyklus 1 typischerweise etwa alle 10 ms. Teilblöcke
  werden spätestens nach 50 ms zur Ausgabe bereitgestellt.
- Beim Verbinden und danach alle **30 Sekunden** synchronisiert der PC die
  ESP-Uhr über einen Zweiwege-Zeitvergleich mit Laufzeitkorrektur. Zu langsame
  Antworten werden verworfen und erneut angefordert. Erst nach bestätigter
  Synchronisierung startet der PC die Messübertragung. Uhranker gelten für drei
  Synchronisationsintervalle. Ohne Erneuerung beendet der ESP die Übertragung.
- Messungen enthalten sowohl die ursprüngliche monotone ESP-Zeit in Mikrosekunden
  als auch die daraus berechnete UTC-Zeit. Die Charts verwenden die monotone Zeit;
  spätere UTC-Korrekturen verändern ihre Zeitachse nicht. Die tatsächliche
  absolute Genauigkeit hängt vom PC-Uhrzustand sowie USB-, Interrupt- und
  Sensortiming ab; das Mikrosekundenformat ist keine Genauigkeitsgarantie.
- Ein Slider stellt das sichtbare Zeitfenster aller vier Charts auf **1 bis 60
  Sekunden**, Vorgabe **10 Sekunden**. Für lange Fenster reduziert nur die
  Anzeige die Punktzahl unter Erhaltung der lokalen Minima/Maxima. Die Aufzeichnung
  behält alle empfangenen Messwerte.
- Nach ESP-Neustart, Verbindungsfehler oder Aufzeichnungsfehler endet die
  Verbindung. Die Anwendung versucht beim Start und danach alle **10 Sekunden**,
  den zuletzt im Firmware-Fenster mit **Connect** geöffneten COM-Port zu verbinden.
  Während eines Firmware-Uploads pausieren diese Versuche. Jede neue Verbindung
  synchronisiert neu und zeigt zunächst nur Live-Daten. Auch nach **Disconnect** wird
  der gespeicherte Port beim nächsten Intervall erneut verbunden.

Die C#-Anzeige erhält nur neue Samples aus einem begrenzten Ringpuffer. Status-
und Aufnahmesteuerung kopieren keine Historie; Chart-Sortierung und Reduktion
halten keine Empfangssperre. Damit kann eine langsame Anzeige den seriellen
Empfang und die CSV-Aufzeichnung nicht über die Historien-Sperre blockieren.
Bei Überlauf der Anzeigehistorie zeigt **Display skips** die nur für die Anzeige
verpassten Werte separat an.

Die Checkbox **Raw Data** ist beim Start nicht angehakt: Die Charts zeigen
dynamische Beschleunigung. Angehakt zeigen sie die unveränderten Rohwerte.

Die Transportanzeige nennt USB/UART, Aufnahmezyklus, aktuellen und maximalen
ESP-Pufferfüllstand, Speicherart, ESP-Sende- und PC-Empfangsraten, maximale
Sendedauer und unvollständige Übertragungen. Diese ESP-Maximalwerte gelten seit
Boot, die PC-Zähler seit Verbindung. Bei UART warnt die App vor einer zu hohen
Ausgaberate. Für vier Sensoren mit vollem Ausgabezyklus 1 natives USB verwenden;
921.600 Baud reichen dafür auch mit kompaktem Protokoll nicht aus.
Die Statushöhe wird passend zur Fensterbreite auf vier bis sechs Textzeilen
begrenzt; dadurch bleibt mehr Platz für die Charts.
Der Statusbereich behält bei wechselnden Meldungen und Zählerwerten seine Höhe.
Längere Texte lassen sich darin vertikal scrollen, ohne die Charts zu verschieben.

Die Firmware-Webanzeige hat einen eigenen PSRAM-Livepuffer für 8.192 Werte
(bei vier Sensoren etwa 2,56 Sekunden). Kompakte Binärantworten und sofortiges
Nachladen weiterer Seiten verhindern regelmäßige Lücken durch langsame
Webabfragen. Der Browser hält auch bei 60 Sekunden das volle Zeitfenster vor;
für die Darstellung bleiben die Originalpunkte mit lokalen Minima/Maxima
und echten Unterbrechungen erhalten. Aufnahmezyklus und gespeicherte Messdaten
werden dadurch nicht verändert.

Oben auf **Status and Information** stehen CPU-Auslastung je Core sowie belegter
interner Heap-RAM und PSRAM, jeweils als Prozentwert und Balken. Die Werte werden
einmal pro Sekunde erfasst und aktualisiert. Die Speicherwerte beziehen sich
auf den verfügbaren Heap; statische Belegungen sind darin nicht enthalten.
Fehlende oder veraltete Messwerte werden als nicht verfügbar angezeigt.

## Aufzeichnung

Die Eingabefelder **max** und **maxmax** speichern ihre Werte automatisch in
`INI/Accelerometer.ini` und laden sie beim nächsten Start wieder. Die Einheit ist
**mm/s²**, der Eingabebereich **0 bis 10000**, ohne Nachkommastellen.
`[ui] threshold_unit = mm/s2` kennzeichnet die gespeicherten Werte. Ältere
Konfigurationen ohne Kennung werden einmalig von m/s² umgerechnet, auf ganze
mm/s² gerundet und auf 10000 begrenzt. Ohne gesetzte Grenzwerte gelten jeweils
10000 mm/s². Charts und Messdateien bleiben in m/s²; die Grenzwerte werden dafür
durch 1000 geteilt. Überschreitet der Betrag des neuesten X-, Y- oder Z-Werts
eines Sensors **max**, wird dessen Chart gelb; oberhalb von **maxmax** orange.
Orange hat Vorrang. Maßgeblich sind die angezeigten Messwerte (dynamisch oder
roh, je nach Einstellung).
Sobald keine Grenze mehr überschritten wird, ist das Chart wieder weiß;
ältere Überschreitungen im sichtbaren Fenster halten die Warnfarbe nicht fest.
In jedem Chart markieren gelbe gestrichelte Linien **+max / −max** und rote gestrichelte Linien
**+maxmax / −maxmax**. Sie folgen den Eingabewerten und dem sichtbaren Zeitfenster.

Nach dem Verbinden laufen die Live-Charts ohne automatische CSV-Aufzeichnung.
Unter **File / Settings** werden die Grenzwerte **max / maxmax** und die
COM-Achsenzuordnung der vier Charts eingestellt. Zur Auswahl stehen die Achsen
**Front**, **Center**, **Rear**, **Front Left**, **Front Right**,
**Rear Right**, **Rear Left** (Achse 1 bis 7). Die Gruppen heißen **Chart 1**
bis **Chart 4**, entsprechend oben links, oben rechts, unten links, unten rechts.
Die Charttitel zeigen in allen Anzeigemodi den ausgewählten Achsennamen.
Jedes Chart zeigt genau eine
der sieben Achsen; jede Achse ist höchstens einem Chart zugeordnet. Wird eine
bereits zugeordnete Achse gewählt, tauschen die beiden Charts ihre Zuordnung.
Änderungen werden sofort in
`INI/Accelerometer.ini` gespeichert. Die optionalen `[ui]`-Einträge
`chart_vl_axes`, `chart_vr_axes`, `chart_hl_axes`, `chart_hr_axes` enthalten
jeweils eine Achsennummer 1–7; ohne Einträge gilt Chart 1=4, Chart 2=5,
Chart 3=6, Chart 4=7.
Vorhandene Mehrfachauswahlen werden beim Laden auf eindeutige Einzelachsen
reduziert und bei der nächsten Zuordnungsänderung im neuen Format gespeichert.
Die **X/Y/Z**-Checkboxen der Hauptanzeige steuern die sichtbaren Beschleunigungs-
und Winkelkurven gemeinsam für alle vier Charts.

Die Checkbox **Positions** wird nur bei erfolgreicher COM-Telemetrieverbindung
angezeigt. Aktiviert blendet sie die jeweils zugeordnete COM-Achse in die
aktuellen Beschleunigungs- oder Winkelcharts ein. Die rechte Y-Achse bleibt
fest bei **−110 bis +110 mm**, relativ zum konfigurierten Achsennullpunkt;
die linke Skala und die X/Y/Z-Auswahl bleiben erhalten. Die Anwendung fragt
alle **50 ms** über `positions.snapshot` die Soll-Positionen aller sieben
Achsen ab. COM-Zeitstempel werden am UTC-Zeitanker der ESP-Messwerte ausgerichtet,
nicht an ihrer Empfangszeit. Ohne synchronisierten ESP-Zeitanker werden keine
Positionskurven mit Sensordaten überlagert. Ohne ESP-Daten läuft die
Positionsanzeige gegen die aktuelle UTC-Zeit. Telemetrieausfälle und Uhrsprünge
unterbrechen die Positionskurve. Bei COM-Verbindungsverlust wird die Checkbox
ausgeblendet und die Positionskurve entfernt; die gewählte Datenanzeige bleibt erhalten.
Telemetrie arbeitet auf einem eigenen Thread. COM liefert einen unveränderlichen
Speichersnapshot ohne Modbus-Zugriff, Bewegungssperren oder Datei-I/O im
Lesezugriff. COM muss für diesen neuen Endpunkt neu gebaut und neu gestartet werden.

**Recording Start** startet eine semikolongetrennte UTF-8-CSV unter
**`LOG/Accelerometer/`**; **Recording Stopp** beendet und flusht sie.
Jeder neue Start öffnet eine neue Datei, ohne ältere Live-Daten nachzutragen.
Jede Sensorabtastung während der Aufnahme ist eine Zeile
mit Sensor-ID und allen drei Achsen. Unterschiedliche Sensorzeitpunkte werden
nicht zu scheinbar gleichzeitigen Zeilen zusammengelegt.
Während einer Aufnahme werden empfangene COM-Soll-Positionen zusätzlich in
`<Sensor-Dateiname>.positions.csv` gespeichert, unabhängig von Chartmodus,
Achsenzuordnung und X/Y/Z-Auswahl. Diese Begleitdatei enthält pro Abfrage eine
Zeile mit `TimestampUtc` (COM-Abfragezeit), `MonotonicMicroseconds` (lokaler
Empfangszeit) und `TargetPosition1` bis `TargetPosition7` in mm. Ausfälle erzeugen
keine erfundenen Positionswerte; nach Wiederverbindung wird weiter aufgezeichnet.
Ohne empfangene Positionsdaten wird keine Begleitdatei angelegt.

Parallel dazu folgt die Anwendung der tatsächlichen Aufzeichnung des
C#-COM-Programms, einschließlich dessen Pause nach zehn Sekunden unveränderter
SimHub-Werte und Fortsetzung bei neuen Werten. Die bestehende, benutzergebundene
lokale Named Pipe bietet dafür die neue schreibgeschützte Operation
`recording.status`: Antwort `Status.Recording`, `Status.RecordingFile` und
`Status.ProcessId`. Der Accelerometer fragt sie im Hintergrund alle 100 ms ab;
hinzu kommen IPC-Laufzeit und das UI-Aktualisierungsintervall. Die Aufnahmen
starten/stoppen daher zeitnah, nicht taktsynchron. Es werden keine
Bewegungsbefehle übertragen und keine Antriebe initialisiert.

Beide Programme müssen mit diesem Stand neu gebaut werden; ein bereits
laufendes COM-Programm benötigt einen Neustart, damit es den neuen Endpunkt
anbietet. Ohne verfügbares COM-Programm bleibt manuelle Aufnahme möglich.
Bei Verlust der COM-Verbindung endet eine von COM gestartete Aufnahme;
eine manuell gestartete läuft weiter. Manuelle Bedienung überschreibt den
aktuellen COM-Aufnahmeabschnitt bis zum nächsten COM-Start/Stopp. Nach einer
ESP-Wiederverbindung wird eine weiterhin aktive COM-Aufzeichnung wieder
übernommen. Der Button steuert ausschließlich die Accelerometer-Aufnahme.

Die Dateinamen entsprechen dem Schema der SimHub-Daten:
`yyyy-MM-dd_HH-mm-ss.csv`, bei Kollisionen `_01`, `_02` usw. Die Namenszeit und
`Timestamp` verwenden die lokale PC-Zeitzone, `TimestampUtc` ist explizit UTC.

| Spalte | Inhalt |
| --- | --- |
| `Timestamp` | Aufnahmezeit lokal, sechs Nachkommastellen |
| `TimestampUtc` | Aufnahmezeit als UTC/ISO-8601 |
| `EspMicroseconds` | monotone Zeit des Sensorsamples seit ESP-Start |
| `SampleIndex` | globale, fortlaufende Sample-Sequenz, uint32 mit Überlauf |
| `BootId` | hexadezimale ESP-Sitzungskennung |
| `Sensor` | `VL`, `VR`, `HR`, `HL` (Port 1 bis 4, nur C#-App) |
| `X_m_s2`, `Y_m_s2`, `Z_m_s2` | Unveränderte Rohbeschleunigung mit kulturunabhängigem Dezimalpunkt |
| `X_dynamic_m_s2`, `Y_dynamic_m_s2`, `Z_dynamic_m_s2` | Dynamische Beschleunigung: Rohwert minus kontinuierlich geschätzter Schwerkraft |
| `X_angle_deg`, `Y_angle_deg`, `Z_angle_deg` | Aktuelle Achsen-Neigungswinkel in Grad |
| `ClockSynchronized` | `1`, wenn der ESP-Zeitanker beim Erfassen gültig war |
| `FifoOverrun` | `1` bei erkanntem Sensor-FIFO-Datenverlust |
| `TimestampEstimated` | `1` bei rekonstruiertem/ersetztem Data-Ready-Zeitpunkt |
| `DroppedSamples` | kumulative Verluste des ESP-Ausgabepuffers |
| `BlockSequence` | Sequenznummer des übertragenen Pakets |

Ohne gültigen UTC-Zeitanker bleiben die beiden Kalenderzeitspalten leer.
Ein eigener Schreibthread puffert Blöcke und flusht spätestens nach einer
Sekunde sowie beim geordneten Trennen. Wenn dessen begrenzte Warteschlange
vollläuft oder Schreiben fehlschlägt, stoppt die Messung mit Fehlermeldung.
Bei einem abrupten Prozessabbruch können noch gepufferte Zeilen fehlen.
Die Anwendung löscht keine alten Messdateien.

Alle Fenster-, Bedien-, Status- und Charttexte stehen in der Sektion
`[Accelerometer]` von `INI/Language.ini`. Einstellungen und ihre Bereiche:

| Einstellung in `INI/Accelerometer.ini` | Bereich / Vorgabe |
| --- | --- |
| `serial.baud` | 115200–2000000; 921600, muss zur Firmware passen |
| `serial.port` | zuletzt mit **Connect** geöffneter COM-Port; wird automatisch gespeichert, leer bis zur ersten Auswahl |
| `clock.sync_interval_s` | 5–300; 30 |
| `clock.max_round_trip_ms` | 1–1000; 100 |
| `firmware.arduino_cli` | leer für Suche oder ausführbare CLI-Datei |
| `firmware.fqbn` | vollständiges ESP32-S3-Boardprofil |
| `ui.window_s` | 1–60; 10 |
| `ui.refresh_ms` | 50–1000; 100 |
| `ui.max`, `ui.maxmax` | Ganze mm/s², 0–10000; jeweils 10000 |
| `ui.threshold_unit` | `mm/s2`; ältere Werte ohne Kennung werden einmalig umgerechnet |

## Validierung

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Accelerometer\build.ps1 -Test
```

Die Tests verwenden einen simulierten ESP-Transport und eine simulierte CLI.
Sie prüfen unter anderem CRC/Fragmentierung/Resynchronisation, das Binärformat
gegen einen unabhängigen Python-`struct`/`zlib`-Vektor, regelmäßigen
Zeitabgleich, Neustarterkennung, alle Sensoren, Verlustzähler, vollständige
CSV-Ausgabe beim Trennen, manuelle Compile/Upload-Reihenfolge, Upload-Abbruch bei
Compilerfehler sowie gerenderte Charts und Slidergrenzen. Testdaten und Bilder
liegen ausschließlich unter `Accelerometer/Tests/work/`.

`Firmware/Tests/WireProtocolTests.cpp` prüft denselben unabhängigen Testvektor
direkt mit dem C++-Encoder/Decoder der Firmware. Mit einem nativen C++14-Compiler
lässt sich dieser Test ohne ESP32 ausführen; beispielsweise in einer Visual-Studio-
Developer-Konsole:

```bat
cl /EHsc /std:c++14 /W4 /WX Accelerometer\Firmware\Tests\WireProtocolTests.cpp /Fe:Accelerometer\Tests\bin\WireProtocolTests.exe /Fo:Accelerometer\Tests\bin\WireProtocolTests.obj
Accelerometer\Tests\bin\WireProtocolTests.exe
```

Die Firmware wurde für die ESP32-S3-Profile mit nativem USB CDC und USB/UART
ohne Compilerwarnungen kompiliert. Eine Übertragung
auf echte Hardware und eine Messung mit den vier angeschlossenen Sensoren
wurden im Rahmen dieser Umsetzung nicht durchgeführt.

Das Binärformat ist in [PROTOCOL.md](PROTOCOL.md) dokumentiert. Die
Registerkonfiguration und FIFO-Behandlung folgen dem
[ADXL346-Datenblatt von Analog Devices](https://www.analog.com/media/en/technical-documentation/data-sheets/ADXL346.pdf).
