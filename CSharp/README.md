# SimHub2SimRig in C#

Die Anwendung besteht aus zwei unabhängig laufenden Windows-Programmen:

| Programm | Zuständigkeit |
| --- | --- |
| `SimHub2SimRigHMI.exe` | Hauptdialog, Achsenanzeige, Senderdiagramm, Wartungsdialog, Analyse mit Zoom und Signalauswahl, Dateiauswahl, Playback-Bedienung und direkter HTTP-Aufruf für das Raumlicht |
| `SimHub2SimRigCom.exe` | Serielle Busse, Modbus RTU, UDP-Empfang, Initialisierung, Homing, Bewegungsplanung, Antriebsstatus, Istpositionsabfrage, Leveling, Lastkalibrierung, Schmierung, Betriebsstunden, Simulation, CSV-Aufzeichnung, CSV-Auswertung und Playback einschließlich Zeitsteuerung |

`SimHub2SimRig.Shared.dll` enthält ausschließlich Konfiguration, Nachrichtenverträge und den IPC-Client. Das HMI referenziert die Com-Implementierung nicht. Es hat keinen Zugriff auf die Antriebssteuerung. Auch Diagrammvorschauen liest und reduziert Com aus den Aufzeichnungsdateien. Beim Playback überträgt das HMI den **Dateinamen**, die Achsenauswahl und die Befehle Play/Pause/Stop/Seek; es überträgt keine Bewegungsdaten und steuert keinen Playback-Takt.

Die Python-Referenz liegt mit ihren Bibliotheken, Werkzeugen und Tests unter
`Python/`. Die Vergleichsskripte in `CSharp/Tests` laden sie von dort. Die von
beiden Versionen genutzten Verzeichnisse `INI` und `LOG` bleiben im
Hauptverzeichnis des Repositorys. CSV-Aufzeichnungen liegen unter `LOG/SimHubData`.

## Bauen und starten

Voraussetzung: Windows x64 mit **.NET Framework 4.8**. Für den normalen Betrieb werden weder Python noch NuGet-Pakete benötigt. Der mit Windows/.NET Framework vorhandene C#-Compiler reicht für den Release-Skript-Build aus. Die Solution verwendet SDK-Projekte mit dem Ziel `net48`; für die Projektunterstützung in VS Code und für `dotnet build` wird zusätzlich ein .NET-SDK benötigt. In einem aktuellen Visual Studio lässt sie sich mit dem .NET-Framework-4.8-Targeting-Pack öffnen.

Aus dem Repository-Verzeichnis:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\CSharp\build.ps1
```

Die Anwendungsdateien liegen anschließend in `CSharp/bin/`. Dort gehören beide EXEs, beide `.exe.config`-Dateien und die gemeinsame DLL zusammen.

### Visual Studio Code

Im Repository `SimHub2SimRig.code-workspace` öffnen. Nach dem Wechsel der
C#-Einstellungen einmal **Developer: Reload Window** ausführen. Unter
**Ausführen und Debuggen** die Konfiguration **SimHub2SimRigHMI** auswählen und
mit **F5** starten. **Strg+Umschalt+B** baut beide Anwendungen samt gemeinsamer
Bibliothek. Die Aufgabe **SimHub2SimRigHMI: Start without debugger** startet das
HMI auch ohne Debugger; sie ist über **Terminal → Aufgabe ausführen** erreichbar.

Der Workspace lädt die vollständige Solution über die C#-Erweiterung und
deaktiviert die automatische Behandlung einzelner `.cs`-Dateien als Programme.
`Program.cs` ist Teil des HMI-Projekts und kein eigenständiges Programm. Ein
Aufruf wie `dotnet build CSharp/HMI/Program.cs` lässt die WinForms-Referenzen,
`Shared` und die übrigen Dialogklassen aus. Der Befehl
`csdevkit.debug.noDebugFileLaunch` gehört zum Einzeldatei-Start und wird von den
bereitgestellten Startkonfigurationen nicht benötigt.

Für Debug-Builds benötigt der Skript-Build zusätzlich ein .NET-SDK. Er verwendet
dessen Roslyn-Compiler für portable PDB-Dateien und kompiliert weiterhin gegen
.NET Framework 4.8. Der Release-Build bleibt ohne SDK möglich. Bei einem normalen
`dotnet build CSharp/SimHub2SimRig.sln` werden ohne separates 4.8-Targeting-Pack
die installierten Framework-Assemblies verwendet; ein vorhandenes Targeting-Pack
hat Vorrang.

Die SDK-Projekte sorgen dafür, dass der C#-Sprachserver das MSBuild des
.NET-SDKs verwendet. Alte Projekte mit `ToolsVersion="15.0"` konnten stattdessen
die installierten Visual-Studio-2017-BuildTools auswählen und beim Laden mit
`GetReferenceNearestTargetFrameworkTask` oder einem nicht erreichbaren
MSBuild-Kindprozess scheitern. Nach dieser Projektumstellung einmal
**Developer: Reload Window** ausführen. Die Anwendungen bleiben bei .NET
Framework 4.8; zusätzliche NuGet-Pakete werden nicht eingebunden.

Die VS-Code-Konfiguration folgt den Hinweisen zur
[C#-Erweiterung für Framework-Projekte](https://code.visualstudio.com/docs/csharp/cs-dev-kit-faq#project-system)
und zum [Desktop-CLR-Debugger mit portablen PDBs](https://github.com/dotnet/vscode-csharp/blob/main/docs/debugger/Desktop-.NET-Framework.md).

Com zuerst starten; in einem zweiten Terminal das HMI starten:

```powershell
.\CSharp\bin\SimHub2SimRigCom.exe
```

```powershell
.\CSharp\bin\SimHub2SimRigHMI.exe
```

Com und HMI können unabhängig gestartet werden. Ist Com beim Start des HMI
nicht erreichbar, erscheint **START** über dem INIT-Button. Ein Klick startet
Com mit der Windows-Prozesspriorität **Hoch (High)** und blendet START aus.
Sobald eine erfolgreiche IPC-Statusabfrage die
Verbindung bestätigt, fordert das HMI automatisch einmal **INIT** an; eine
feste Wartezeit gibt es nicht. Ohne Klick wird Com nicht gestartet. Ist Com
bereits erreichbar, bleibt der bisherige manuelle INIT-Ablauf verfügbar.
Com wartet nach dem Start auf einen ausdrücklichen **INIT**-Auftrag aus
dem HMI. Vorher werden keine seriellen Ports geöffnet und keine Antriebe
initialisiert. Das HMI zeigt einen großen **INIT**-Button; alle anderen
Bedienfunktionen einschließlich Licht und Moduswahl sind gesperrt. Ist Com
nicht erreichbar, ist INIT gesperrt und START verfügbar.

Nach einem Klick auf **INIT** öffnet Com die Ports und führt den bisherigen
Homing-/Positionierablauf aus. Währenddessen zeigt das HMI den Fortschritt und
sperrt auch den INIT-Button. Nach erfolgreichem Abschluss erscheint die normale
Achsentabelle und die Bedienung wird freigegeben. Schlägt die Initialisierung
fehl, bleiben die übrigen Funktionen gesperrt und INIT kann erneut angefordert
werden. Die jeweilige INI wird beim Programmstart geladen; Änderungen an Ports,
Geometrie oder Bewegungsparametern erfordern einen Neustart.

Bis zum erfolgreichen Abschluss der Initialisierung verwirft Com alle
SimHub-Telegramme, auch `START`, `POSITIONS`, `END` und `SHUTDOWN`. Sie setzen
weder Verbindungs- noch Aufzeichnungszustand und werden nicht später
nachgeholt. Das Beenden von Com über Konsole oder IPC bleibt möglich.

Kann Com einen seriellen Port nicht öffnen (zum Beispiel weil er belegt oder
nicht verfügbar ist), wird derselbe Port nach der unter `[modbus]` in
`INI/SimHub2SimRigCom_MODBUS.ini` konfigurierten Wartezeit `port_open_retry_delay_ms`
(in Millisekunden)
erneut geöffnet (Standard: **10 Sekunden**, auch ohne Eintrag),
bis der Zugriff gelingt oder Com beendet wird. Konsole, Log und HMI-Status
zeigen dabei zum Beispiel `COM Error (COM6) - I try again in 10 seconds` und
die Fehlerursache. Erst wenn alle Ports geöffnet sind, beginnt die
Antriebsinitialisierung. Das Beenden von Com unterbricht die Wartezeit sofort.

Die Treiberparameter der Initialisierung stehen in der COM-INI unter
`[a6_init]`. Jeder Schlüssel nennt den A6-Parameter, zum Beispiel `c03_02`
für `C03.02` an Modbus-Adresse `0x0302`; die Kommentare beschreiben Bedeutung,
Einheit und bisherige Vorgabe. Dort sind auch die Wartezeiten vor dem
Parameterschreiben und Speichern sowie nach dem Speicherbefehl einstellbar.
A6.json und SetParameters verwenden unskalierte Registerwerte. Nur die HMI
teilt Bereichsgrenzen, Default und Antriebswerte durch `Factor`; beim Editieren
rechnet sie exakt in den ganzzahligen Rohwert zurück. `180 / 100` wird damit
als `1,8` angezeigt. Wenn C04.01 bereits dem konfigurierten Zielwert entspricht,
lädt INIT für die aktuelle Achse alle Werte aus `A6.json`, die vom jeweiligen
Default abweichen. Geschrieben werden die unveränderten Rohwerte mit der zu
`dataType` passenden Registerbreite. C00.22 ist als INI-Basiswert vorbelegt;
ein abweichender JSON-Wert ersetzt diesen Eintrag. C0A ist aus dem JSON-Katalog
entfernt; notwendige Kommunikationsregister werden weiterhin intern verwendet.

`INI/A6.json` enthält lokale Antriebswerte und wird nicht versioniert. Beim ersten
HMI-Start wird eine fehlende Datei automatisch aus `INI/Templates/A6.template.json` angelegt.
Die versionierte Vorlage enthält für alle sieben Antriebe ausschließlich die
Default-Werte und keine Lesefehler. Bestehende Dateien werden nicht überschrieben.
Auch COM kann die Datei bei INIT oder Parameterübertragungen selbst anlegen.
Die neue Datei wird erst nach vollständiger Prüfung bereitgestellt, sodass auch
gleichzeitige Starts keine teilweise geschriebene Konfiguration lesen.
`readOnly` übernimmt die Angabe aus der Handbuchspalte „Modification Mode“.
Solche Status-/Rückmeldwerte bleiben sichtbar und werden weiterhin gelesen,
aber bei INIT übersprungen. Die HMI sperrt ihre Eingabezellen und COM weist
Uploadlisten mit schreibgeschützten Parametern vor dem ersten Schreibzugriff ab.

Im A6-Dialog überträgt Upload alle editierten Parameter des ausgewählten Antriebs,
auch außerhalb der sichtbaren Parametergruppe. COM führt PrepareParameters,
SetParameters und FinalizeParameters mit `save=false` und `init=false` aus.
Erst nach erfolgreichem Abschluss aktualisiert COM die Rohwerte dieser Achse
atomar in A6.json. Die HMI lädt die Datei neu und entfernt die roten Rahmen der
bestätigten Werte. Ausstehende Änderungen anderer Antriebe bleiben erhalten;
bei Fehlern bleiben die editierten Werte für einen erneuten Versuch erhalten.

Die übrigen Standardwerte erzeugen dieselben
Telegramme wie bisher. Die neue Sektion
muss beim Aktualisieren einer bestehenden COM-INI übernommen werden;
ungültige Werte werden vor dem Öffnen der Ports zurückgewiesen.

Bei jedem INIT wird für alle aktivierten Achsen geprüft, ob Parameter neu gesetzt
werden müssen. Weicht der zuvor gelesene Wert von `C04.01` vom konfigurierten
`c04_01` ab, verwendet INIT die feste INI-Parameterliste. Das ist kein Vergleich aller
Treiberparameter. `C04.11 = 0` zum Abschalten des Servos und die Speicherbefehle
`C0A.05 = 1/0` bleiben feste Ablaufbefehle. Minimum, Maximum und Homing-Offset
stehen in jeder Achsdefinition (Achsen 4–7 gemeinsam in `[axis_4_7]`) und werden
achsabhängig umgerechnet. Die Referenz-Umrechnungswerte stehen unter `[control]`
in der General-INI. Die eigentliche Referenzfahrt übernimmt `c10_00`,
verwendet für Beschleunigungs- und Bremszeit aber `homing_accel_ms` und
`homing_decel_ms` aus `[HOMING]`.

Bei bestehenden INIs die Grenz- und Homingwerte aus `[motion_limits]` in jede
vorhandene RIG-Achssektion (`[axis_1]` bis `[axis_3]` und `[axis_4_7]`)
übernehmen. Die Referenz-Umrechnungswerte aus `[motion_limits]` kommen nach
`[control]` in die General-INI; die leere Sektion `[motion_limits]` entfällt.
`stroke_mm` entfällt; der Bewegungsbereich ergibt sich aus
`maximum_mm - minimum_mm`.

Com lädt `INI/SimHub2SimRigCom_MODBUS.ini`, `INI/SimHub2SimRigCom_RIG.ini`, `INI/SimHub2SimRigCom_A6.ini` und `INI/SimHub2SimRigCom_General.ini`, HMI sucht `INI/SimHub2SimRigHMI.ini`, jeweils ausgehend vom EXE-Verzeichnis in den übergeordneten Verzeichnissen. Jedes Programm lädt nur seine eigene Konfiguration. Alternativ lässt sich das Datenverzeichnis explizit angeben:

```powershell
.\CSharp\bin\SimHub2SimRigCom.exe --root H:\SimHub2SimRig
.\CSharp\bin\SimHub2SimRigHMI.exe --root H:\SimHub2SimRig
```

In der HMI-INI legt `[ui] monitor = 2` den Startmonitor fest. `1` entspricht dem
Windows-Anzeigegerät `DISPLAY1`, `2` dem Gerät `DISPLAY2` usw. Fehlt der gewählte
Monitor, startet HMI auf dem primären Monitor. Ohne den Eintrag gilt `2`.
Eine Änderung wird beim nächsten HMI-Start übernommen.

Im aktiven Modus laufen Hub-Statusüberwachung und Sender-Zeitmessung auch ohne
geöffnetes HMI weiter. Zusätzlich misst Com direkt nach jedem UDP-Empfang den
Abstand zum vorherigen SimHub-Telegramm in Millisekunden, vor Verarbeitung und
Bewegungssperren. Beide Messreihen halten jeweils bis zu 6.000 Werte im
Arbeitsspeicher von Com vor; eine Speicherung auf Platte erfolgt wie bisher
nicht. Das erneute Öffnen des HMI übernimmt beide Messhistorien und den
aktuellen Betriebszustand von Com. Nach einem Com-Neustart sind die Caches leer.
Nach einem erkannten SimHub-Verbindungs-Timeout beginnt mit dem nächsten
Telegramm eine neue Abstandsfolge; die bisherige Historie bleibt erhalten.
Auch vor INIT wird der Empfangsabstand gemessen, ohne die Telegrammbefehle
auszuführen oder Verbindungs- und Aufzeichnungszustand zu ändern.

Bleiben alle sieben Rohwerte gültiger SimHub-`POSITIONS`-Telegramme länger als
zehn Sekunden unverändert, schließt Com die aktuelle CSV-Aufzeichnung.
Identische Telegramme und wiederholte `START`-Befehle starten sie nicht erneut.
Sobald sich mindestens ein Rohwert ändert, beginnt automatisch eine neue
CSV-Datei. Die SimHub-Verbindung, Bewegungssteuerung und Spiel-Sperren bleiben
während dieser Aufzeichnungspause aktiv; `END` und Verbindungsabbruch beenden
die Sitzung weiterhin. Das HMI zeigt die Aufzeichnungspause im Status an.

Über dem HMI-Diagramm wählen die RadioButtons **SimHub**, **ModBus** und
**Beide** die sichtbaren Messreihen aus. Standard ist **Beide**: SimHub erscheint
orange, ModBus blau. Die Auswahl ändert nur die Anzeige; beide Caches werden
weiter gefüllt. Zeitfenster, Aktualisierungstakt und feste Millisekundenachse
bleiben für beide Kurven gleich. Jede Kurve verankert ihren neuesten Messwert
bei null, entsprechend der bisherigen Darstellung des Senderdiagramms.

Unter **Mode** wählen zwei separate Menüeinträge unterhalb einer Trennlinie den
Sendertakt, unabhängig von **Active** bis **Inactive**:

- **Oversampling** (Voreinstellung): Der Sender arbeitet wie bisher unabhängig
  im über `sender_cycle_ms` eingestellten Takt und übernimmt die neuesten Daten.
- **SimHub Cycle**: Jedes übernommene gültige `POSITIONS`-Telegramm weckt den
  ModBus-Thread unmittelbar. Dieser übernimmt den neuesten vollständigen
  Datensatz und sendet erforderliche Positionsänderungen samt Trigger an die
  Achsen. Identische Positionswerte durchlaufen ebenfalls einen gemessenen
  Zyklus; die bestehende Änderungsschwelle verhindert unnötige Schreibzugriffe.
  Mehrere noch ausstehende Datensätze werden zum neuesten zusammengefasst.

Hub-Fehlerüberwachung, Bewegungssperren, Telemetrie, Aufzeichnung und Playback
bleiben in beiden Varianten aktiv. Ohne neue Positionsdaten entstehen im
SimHub-Cycle-Modus keine zusätzlichen ModBus-Zyklusmesswerte; die
SimHub-Empfangsmessung läuft unverändert weiter. Ein Moduswechsel oder eine
Betriebssperre beginnt die nächste ModBus-Abstandsfolge neu, die vorhandene
Historie bleibt erhalten. Die Auswahl ist nach INIT verfügbar und während
Wartung, Analyse oder laufenden Operationen gesperrt. Com hält sie auch bei
geschlossenem HMI; nach einem Com-Neustart gilt wieder Oversampling.

Die Statusausgabe steht am unteren Rand des HMI über die gesamte Fensterbreite
und zeigt die letzten drei Meldungen als Tabelle mit den Spalten **Datum**,
**Uhrzeit**, **PROZESS** und **Message**. In der Prozessspalte stehen `COM` oder
`HMI`; Datum und Uhrzeit werden separat vom Meldungstext dargestellt.
Unveränderte
Statusabfragen erzeugen keine doppelten Einträge. Die letzten drei
Com-Ausgaben werden ebenfalls über IPC übertragen und nach einem HMI-Neustart
wieder angezeigt.

Ein Doppelklick auf die Statusleiste öffnet die **Meldungen seit HMI-Start**.
Dieser Dialog zeigt alle während der aktuellen HMI-Sitzung eingegangenen
Meldungen mit Zeitstempel und Herkunft. Neue Meldungen werden auch im offenen
Dialog ergänzt; vertikale und horizontale Scrollleisten erlauben das Lesen
älterer beziehungsweise langer Ausgaben. Beim Zurückscrollen bleibt die
Leseposition erhalten. Mit einem Neustart des HMI beginnt eine neue Historie.

Com protokolliert `HMI connected`, `HMI disconnected` und bei einer angenommenen
Initialisierungsanforderung `INIT request received by HMI`. Das HMI kennzeichnet
seine Statusabfragen mit einer Sitzungs-ID; nach fünf Sekunden ohne Kontakt
wird die Trennung gemeldet. Diese Erkennung dient der Statusausgabe und
beeinflusst weder Initialisierung noch laufende Vorgänge.

Nach einmal erfolgreichem INIT ist kein geöffnetes HMI mehr erforderlich.
Das Schließen oder der Verlust des HMI ändert den Zustand von Com nicht:
SimHub-Verarbeitung, Bewegung, Aufzeichnung, Statusabfragen sowie laufendes
Leveling, Schmierung oder Playback laufen unverändert weiter. INIT gilt bis zum
Beenden des Com-Prozesses. Ein neu gestartetes HMI übernimmt diesen Zustand;
Wartungs- und Analysefenster können zur Bedienung laufender Vorgänge erneut
geöffnet werden. Das ausdrückliche Schließen eines einzelnen Wartungs- oder
Analysefensters behält seinen bisherigen Abschlussablauf.

Ein vollständiges Abschalten erfolgt über das Schließen des Com-Fensters,
Strg+C im Com-Terminal oder:

```powershell
.\CSharp\bin\SimHub2SimRigCom.exe --shutdown
```

Dieser Befehl wartet auf die vollständige Abschaltsequenz und liefert bei einem Fehler einen Exitcode ungleich null. Das bestehende UDP-Protokoll mit `SHUTDOWN_ACCEPTED`, `SHUTDOWN_COMPLETE` und `SHUTDOWN_ERROR` bleibt zusätzlich erhalten.

### Com-Fenster schließen

Die Com-EXE startet einen sichtbaren Konsolenprozess und einen fensterlosen
Kommunikationsprozess **aus derselben EXE**. Nur der Kommunikationsprozess
besitzt die Antriebsverbindungen. Es bleibt bei zwei Anwendungs-EXEs; im
Task-Manager können während des Betriebs zwei Com-Prozesse erscheinen.

Das Konsolenfenster und der Kommunikationsprozess sind über eine geerbte
anonyme Pipe gekoppelt. Beim Schließen des Fensters fordert der Close-Handler
das Abschalten an. Endet der Konsolenprozess ohne diesen Handler, erkennt der
Kommunikationsprozess die geschlossene Pipe ebenfalls. Dadurch kann er die
bisherige Abschaltsequenz auch nach dem Verschwinden des Fensters beenden:

1. Laufende Vorgänge stoppen und Aufzeichnung schließen.
2. Zentrieren und die Hubachsen absenken.
3. Servos deaktivieren und alle Modbus-Verbindungen schließen.
4. Den Kommunikationsprozess beenden.

Während des Absenkens bleiben die Ports noch belegt und eine neue Com-Instanz
wird abgewiesen. Der Fortschritt steht in `LOG/simhub2simrig-com.log`; ein
erfolgreicher Abschluss endet mit `SHUTDOWN_COMPLETE`. Das HMI zeigt während
der Abschaltung deren aktuellen Schritt und sperrt neue Bewegungsaufträge.
Der Konsolenprozess gibt die PID des Kommunikationsprozesses aus; zum Debuggen
der Bewegungslogik lässt sich ein Debugger an diese PID anhängen.

Dieses Verhalten behandelt das Schließen beziehungsweise den Verlust des
Konsolenfensters. Stromausfall, das erzwungene Beenden des eigentlichen
Kommunikationsprozesses und ein sofortiger Windows-Neustart können keine
vollständige Software-Abschaltsequenz garantieren. Ein geordneter Shutdown wird
weiterhin auch mit `--shutdown` angefordert.

Hintergrund zur kurzen Windows-Frist für Konsolen-Close-Handler:
[Microsoft: HandlerRoutine](https://learn.microsoft.com/en-us/windows/console/handlerroutine).

## Simulation

```powershell
.\CSharp\bin\SimHub2SimRigCom.exe --simulate --root <separates-Testverzeichnis>
.\CSharp\bin\SimHub2SimRigHMI.exe --root <separates-Testverzeichnis>
```

In das Testverzeichnis vorher die COM-, HMI- und A6-Vorlagen aus `INI/Templates/` in dessen Unterordner `INI/Templates/`, außerdem `INI/Language.ini` kopieren. Fehlende lokale Einstellungen werden beim Start aus den Vorlagen erzeugt. `--simulate` konstruiert keine seriellen Ports. Die simulierten Antriebe verarbeiten echte RTU-Bytefolgen; Com, UDP, HMI, Aufzeichnung und Playback laufen ansonsten unverändert. Das HMI kennzeichnet diesen Betrieb mit `SIMULATION`. Die Antriebssimulation quittiert Bewegungen unmittelbar; die separat aufgezeichnete Trapezsimulation entspricht der Python-Berechnung.

Simulation schreibt ebenfalls JSON-Zustand und CSV-Dateien und wendet die Aufbewahrungsfrist an. Ein eigenes Testverzeichnis hält diese Daten vom produktiven Zustand getrennt. Pro Windows-Benutzer darf genau eine Com-Instanz laufen, einschließlich Simulation.

## Vorhandene Dateien

Die bestehenden Formate werden weiterverwendet:

- `INI/SimHub2SimRigCom_MODBUS.ini`: Ports, Modbus-Einstellungen und Buszuordnung.
- `INI/SimHub2SimRigCom_RIG.ini`: Geometrie und Achsenparameter einschließlich achsbezogener Weggrenzen und Homing-Offsets; `[axis_4_7]` fasst Achsen 4 bis 7 zusammen.
- `INI/SimHub2SimRigCom_A6.ini`: Treiberparameter und Wartezeiten aus `[a6_init]`.
- `INI/SimHub2SimRigCom_General.ini`: Bewegung, Homing, Aufzeichnung, Leveling, Schmierung und Telemetrie. `axis_status_refresh_ms` steht unter `[control]`.
- `INI/SimHub2SimRigHMI.ini`: Anzeigeaktualisierung, Diagramme, Farben und optionale Raumlicht-Einstellungen. Positionierungsbereiche und Schmierungswarnschwellen liefert Com per IPC; HMI benötigt keine Com-INI.
- `INI/Language.ini`: HMI-Texte einschließlich Menüs, Radiogruppen, Dialogbuttons,
  Tabellen, Diagrammen, Anzeigeformaten und dynamischen Statusmeldungen. Nach
  Änderungen das HMI neu starten. Benannte Platzhalter wie `{error}` oder
  `{value:.2f}` beibehalten. Die Abschnitte `MessagePatterns` und `MessageTexts`
  ordnen bekannte Com-Meldungen konfigurierbaren Anzeigetexten zu; rohe Logdaten,
  Protokollwerte, Dateinamen und unbekannte Geräte-/Betriebssystemdetails bleiben
  erhalten. Der Projektagent `hmi-language` prüft gemäß `AGENTS.md` jede weitere
  HMI-Änderung. Der Build führt zusätzlich den statischen Sprachcheck aus.
- `INI/leveling_offsets.json`, `INI/grease_data.json`, `INI/simrig_load_values.json`: bestehender persistenter Zustand; Schreiben erfolgt über eine temporäre Datei mit atomarem Austausch.
- `LOG/SimHubData/*.csv`: bisherige und neue Aufzeichnungsformate; neue Dateien enthalten dieselben 58 Spalten einschließlich Istpositions-Zeitstempel, Alter und Bodenlasten.
- `INI/room_light.ini`: private Lichtkonfiguration; alternativ `[room_light]` in der HMI-INI. Der Platzhalter `{status}` wird durch `0` oder `1` ersetzt. Nur das HMI ruft die URL auf.

Die vier lokalen COM-INI-Dateien sowie `SimHub2SimRigHMI.ini` und
`Accelerometer.ini` sind von Git ausgeschlossen. Versioniert und
ausgeliefert werden die gleichnamigen Vorlagen mit der Endung `.template.ini` in
`INI/Templates/`. Jedes Programm legt seine fehlenden lokalen Dateien beim Start als vollständige
Kopien ihrer Vorlagen an; vorhandene Einstellungen bleiben erhalten. Die Vorlagen
bleiben verfügbar.

Die Spalte **State** wertet `U40.43` wie die Python-Version aus: `0` und `5`
werden als `OK` angezeigt, `1` als `Servo off`, `2` als `Ready / stopped`,
`3` als `Start locked` und `4` als `Positioning locked`. Das IPC-Feld `Error`
behält aus Kompatibilitätsgründen seinen bisherigen Namen; sein Wert ist keine
pauschale Alarmnummer. Der separate ServoStatus aus `U41.0A` wird ebenfalls
berücksichtigt: ServoStatus `3` bleibt als tatsächlicher Antriebsfehler sichtbar,
auch wenn `U40.43` gleichzeitig `0` oder `5` enthält.

Während eines laufenden SimHub-Spiels setzt Com die zyklischen Load-Abfragen
für alle sieben Antriebe aus; das HMI zeigt die Load-Felder dann leer an.
Antriebsstatus und im Modus `actual_positions` die Istpositionen werden weiter
abgefragt. Nach `END` oder einem SimHub-Verbindungsabbruch beginnen die
Load-Abfragen wieder. Wie in Python ist dafür der Spielzustand maßgeblich;
eine bestehende, aber inaktive SimHub-Verbindung unterdrückt die Abfragen nicht.

Eine reine HMI-Aktualisierung lässt sich bei laufendem Com separat bauen. Das
HMI vorher schließen:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\CSharp\build.ps1 -HmiOnly
```

Damit werden weder Com noch dessen gemeinsame DLL ersetzt. Ein abweichendes
Buildverzeichnis ist über `-OutputDirectory <Verzeichnis>` möglich.

Der Sender und die Aufzeichnung verwenden wiederverwendbare, hochauflösende
Windows-Timer mit sofortiger Shutdown-Unterbrechung. Auch die seriellen
Zwischenpausen und Antwortabfragen warten über einen Timer mit einer höchstens
0,5 ms langen Feinwartephase. Die konfigurierten RTU-Pausen bleiben erhalten.
Während eines Spiels
entfallen zusätzlich die drei Homing-Abfragen je Statusprüfung; Fehlerstatus,
ServoStatus, Hub-Interlock und angeforderte Istpositionen werden weiter geprüft.
Außerhalb des Spiels werden Homing und Lastwerte wieder aktualisiert.

Die CSV-Aufzeichnung kopiert den Bewegungszustand kurz unter einer Sperre und
führt Berechnung, Formatierung und Dateizugriffe anschließend außerhalb dieser
Sperre aus. Gepufferte Zeilen werden spätestens beim nächsten Aufzeichnungstakt
nach einer Sekunde sowie bei END und geordnetem Shutdown ausgeschrieben. Bei
einem Prozessabbruch können noch gepufferte Daten fehlen. Messverfahren und
reproduzierbare Performance-Prüfungen stehen in [PERFORMANCE.md](PERFORMANCE.md).

Die Tabellenköpfe und Werte im Hauptfenster sind zentriert. Die Bedienknöpfe
stehen in festen Spalten: Leveling Start/Stop/Lastwerte speichern, Licht
Ein/Aus sowie Maintenance/Analysis. Das Senderdiagramm zeigt 0–100 ms. Sein
x-Bereich bleibt fest bei `-trigger_chart_window_s` bis `0` (neuester Messwert),
mit gleichbleibender Teilung und ohne Achsentitel unterhalb des Diagramms.

Beispiel für eine lokale Lichtkonfiguration:

```ini
[room_light]
uri = http://127.0.0.1/light?status={status}
request_timeout_ms = 5000
```

Bei Playback müssen die vier Hubachsen gemeinsam ausgewählt werden. Einzelne Achsen 1–3 bleiben separat auswählbar. Die C#-Version behebt die bisherige Zuordnung ausgewählter Playback-Achsen: Eine Auswahl von Achse 3 wird tatsächlich an Achse 3 gesendet. Auch eine Pause innerhalb eines langen Abstands zwischen zwei Samples hält die Ausgabe an.

## Sprungantworten

**Tools → Step Responses** ist nach INIT verfügbar, solange keine SimHub-
Verbindung und kein anderer Bewegungsdialog aktiv ist. Beim Öffnen fährt Com
alle Achsen in die Mitte. Solange der Dialog offen ist, werden sämtliche
SimHub-Telegramme verworfen; sie aktivieren weder Verbindung noch Aufzeichnung
und werden nach dem Schließen nicht nachgeholt.

Oberhalb des Diagramms wird mit RadioButtons genau eine Achsengruppe gewählt:
**1 (Front)**, **2 (Middle)**, **3 (Rear)** oder **4–7 (Heave)**.
Die vier Hubachsen erhalten immer denselben
Hub relativ zu ihrer kalibrierten Mitte und werden gemeinsam ausgelöst.
**Stroke (mm)** bezeichnet den gesamten Weg zwischen den beiden Sprungpositionen:
Bei 100 mm fährt die Auswahl auf **+50 mm → −50 mm → +50 mm → 0**. Die zulässige
Eingabe beträgt **10–200 mm**, die Pause **1–10 Sekunden**. Nach jeder der ersten
drei Fahrten beginnt die Pause, sobald alle gewählten Achsen am Ziel sind.
Com prüft auch die konfigurierten Achsgrenzen einschließlich Kalibrierung.

Während Fahrt und Pausen liest ein eigener Messworker je Modbus-Verbindung die
Istpositionen aller aktivierten Achsen ohne zusätzliche Pollingpause. Die
normalen Telemetrieabfragen pausieren dabei. Die RTU-Zwischenpausen bleiben
wirksam. Com speichert das bestehende CSV-Format unter
`LOG/SimHubData/SA_<Datum>_<Uhrzeit>.csv` und schließt die Datei nach dem Ablauf.
Danach aktualisiert der Dialog automatisch die Dateiliste, wählt genau diese
Aufnahme aus und lädt ihre Daten ins Diagramm. Das funktioniert auch, wenn die
Aufnahme vollständig zwischen zwei HMI-Statusabfragen endet. Spätere manuelle
Dateiauswahlen bleiben bis zur nächsten abgeschlossenen Aufnahme erhalten.
Zoom und Achsenfarben entsprechen der Analyse.
Das Sprungantwortdiagramm zeigt eine gemeinsame Sollkurve und die Istkurven
der gewählten Gruppe. Unter **Displayed axes** lassen sich die Istkurven
einzeln ein- und ausblenden, auch während einer Aufnahme. Die gemeinsame
Sollkurve gehört weiterhin zur gesamten Gruppe.
Die Sollkurve hält den bisherigen Wert bis zur senkrechten Sprungkante.
Neue `SA_`-Dateien enthalten dafür `TargetPositionTimestamp`: den Sendezeitpunkt
der steigenden Modbus-Triggerflanke auf dem ersten beteiligten Bus. Die Anzeige
verwendet diesen Zeitpunkt unabhängig vom späteren CSV-Aufzeichnungszyklus.
Bei älteren Dateien ohne dieses Feld liegt die Kante beim aufgezeichneten
Sollwertwechsel.
Die Istkurven werden anhand ihrer Messzeitstempel linear interpoliert und als
durchgehende Linien angezeigt. Die CSV-Dateien behalten ihre originalen Messwerte.

Sprungantworten beschreiben den Weg ab Messbeginn: Soll- und Istpositionen
starten bei **0 mm**, auch wenn die Antriebe unterschiedliche Kalibrierungswerte
haben. Die Kalibrierung bestimmt die physische Mittelstellung. Neue `SA_`-Dateien
speichern bereits relative Positionen; vorhandene `SA_`-Dateien werden für die
Vorschau auf ihren jeweiligen Startwert bezogen.
Der Sprungantwortdialog zeigt ausschließlich `SA_`-Dateien, der
Analysedialog ausschließlich Aufnahmen ohne dieses Präfix.

Der Start und die Parameter sind während eines Ablaufs gesperrt. Zum regulären
Schließen des Dialogs muss der Ablauf beendet sein. Bei einem Abfragefehler
bleibt eine geschlossene Teilaufnahme erhalten; Com versucht, die Achsen wieder
in die Mitte zu fahren. Das Beenden von Com unterbricht die Messung über den
bestehenden Shutdown-Ablauf.

## Prozesskommunikation und Interlocks

Die versionierte lokale Named Pipe `SimHub2SimRig.v1.<Windows-SID>` ist durch eine ACL auf den aktuellen Windows-Benutzer beschränkt. Nachrichten bestehen aus JSON mit Zeilenabschluss. Com prüft Betriebszustand, Achsengruppen, Dateinamen, Wertebereiche und konkurrierende Vorgänge selbst; die Sperren hängen nicht vom Zustand der HMI-Buttons ab. Das IPC-Protokoll bietet keine beliebigen Registerschreibbefehle.

Die schreibgeschützte Operation `recording.status` liefert den tatsächlichen
CSV-Aufnahmestatus als `Status.Recording`, die Datei als `Status.RecordingFile`
und `Status.ProcessId`. Der C#-Accelerometer folgt damit Start, Stopp und
inaktivitätsbedingten Pausen der COM-Aufzeichnung. Die Abfrage benötigt keine
Antriebsinitialisierung, registriert keine HMI-Sitzung und verändert keine
Bewegungszustände. Die Aufzeichnungssynchronisierung erfolgt durch Abfragen
im Hintergrund, nicht taktsynchron. Einzelheiten stehen in
[`Accelerometer/README.md`](../Accelerometer/README.md).

`positions.snapshot` liefert zusätzlich `Positions.UtcUs` (UTC-Abfragezeit in
Mikrosekunden seit Unix-Epoche) und `Positions.Target` (sieben Soll-Positionen in
mm relativ zum jeweiligen konfigurierten Nullpunkt). Der Accelerometer fragt
diese schreibgeschützte Operation alle 50 ms auf einem separaten Thread ab.
Der Endpunkt benötigt weder INIT noch eine HMI-Sitzung und liest einen atomar
veröffentlichten Speichersnapshot ohne Bewegungs-, Recorder- oder Modbus-Sperre.
Die sieben Werte stammen aus dem letzten gemeinsam ausgelösten Sollwertstand.

Das Positionsmodell verwendet intern absolute Antriebskoordinaten und startet
für Sollwert und berechnete Position am jeweiligen `zero_offset_mm`.
HMI, Positions-Telemetrie und CSV ziehen diesen Offset für die Ausgabe ab.
Dadurch zeigen sie bereits vor dem ersten Sollwert 0 mm relativ zum Nullpunkt;
ein Hub-Offset von 70 mm erzeugt beim Start keinen künstlichen Wert von −70 mm.

Ein Bus-Worker serialisiert jeden COM-Port. Unicast-Schreibaufträge verschiedener Busse können parallel laufen. Vor einem Broadcast werden alle bereits eingereihten Transfers abgeschlossen und deren Fehler geprüft. Erst danach werden beide Triggerflanken auf alle Busse verteilt. Wortreihenfolge wird wie zuvor einmal pro Verbindungssitzung über `0x0A06` ermittelt. CRC-Wiederholungen und die bestehende Toleranz für fehlende Schreibantworten bleiben erhalten.

Das Leveling portiert den aktiven Python-Ablauf `leveling4`/`level2`: Medianmessung, feste Referenzachse, dreistufige Korrektur, Filter, Integralanteil, Offsetbegrenzung, unabhängige Verifikation sowie Rücknahme schlechterer Korrekturen. Die früheren, im Programm nicht aufgerufenen alternativen Leveling-Experimente verbleiben in der Python-Referenz.

## Tests

```powershell
python -m pip install -r Python/requirements.txt -r Python/requirements-dev.txt
powershell -NoProfile -ExecutionPolicy Bypass -File .\CSharp\build.ps1 -Test
python .\CSharp\Tests\run_python_tests.py
```

`-Test` erzeugt seine Referenzen bei jedem Lauf direkt mit der unveränderten Python-Kommunikations-/Bewegungsimplementierung. Es prüft:

- 12.000 deterministische RTU-Testvektoren für FC03, FC06 und FC10, einschließlich CRC.
- 7.049 Einheitenumrechnungen und 126 Zielpositionsfälle.
- 112 Bewegungsabläufe mit beiden Wortreihenfolgen und allen sieben Achsen.
- Vollständige Initialisierung und Abschaltung sowie Leveling-Korrekturen einschließlich Rücknahme; Vergleich der Telegramme pro physischem Bus in ihrer Reihenfolge.
- Simulationsdynamik, Bodenabweichungen, Lastkalibrierung, CSV-Kompatibilität und begrenzte Diagrammvorschauen.
- CRC-Fehler, Wiederholungen, Fehlerantworten, Wartungssperren und Broadcast-Barrieren.
- UDP und Named Pipes, Wartungsbewegungen, Homing, Schmierung, Aufzeichnung, Playback, Pause, Seek und Wiederherstellung der Planner.
- Start und Abschaltung der tatsächlich gebauten Com-EXE und Abweisung einer zweiten Instanz.
- Assembly-Trennung und gerenderte WinForms-Fenster, einschließlich Mindestgröße.

Der Testlauf öffnet ausschließlich simulierte Antriebe. Testdaten liegen unter `CSharp/Tests/work/`, Renderbilder unter `CSharp/Tests/screenshots/`, der maschinenlesbare Ergebnisbericht in `CSharp/Tests/test-results.json`. Testprogramme werden getrennt unter `CSharp/Tests/bin/` gebaut. Die Python-Dateien werden für diese Regressionen als Referenz behalten und gehören nicht zum Laufzeitpaket.

Eine zusätzliche Kontrolle an realen RS-485-Adaptern und Antrieben wurde bei der Umsetzung nicht ausgeführt. Bytegleichheit in den geprüften Softwareabläufen ersetzt keine Messung von Bus-Timing oder realen Antriebsantworten.

## Laufzeitpaket erstellen

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\CSharp\package.ps1
```

Das Skript erstellt unter `CSharp/dist/` ein neues Verzeichnis mit genau zwei Anwendungs-EXEs, gemeinsamer DLL, Laufzeitkonfiguration, Sprachdatei und den COM-, HMI-, Accelerometer- und A6-Vorlagen unter `INI/Templates/`. Fehlende lokale Einstellungen werden beim ersten Start des jeweiligen Programms aus ihren Vorlagen erzeugt; lokale Konfigurationen werden nicht paketiert. Es ersetzt keine vorhandene Installation. Private Lichtkonfiguration und vorhandene Kalibrierungs-/Wartungsdateien werden nicht automatisch in ein neues Paket kopiert; bei Übernahme einer bestehenden Installation deren lokale Dateien beibehalten.
