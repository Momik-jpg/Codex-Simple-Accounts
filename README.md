# Codex Simple Accounts

[![CI](https://github.com/Momik-jpg/Codex-Simple-Accounts/actions/workflows/ci.yml/badge.svg)](https://github.com/Momik-jpg/Codex-Simple-Accounts/actions/workflows/ci.yml) [![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Eine lokale Windows-App zum Verwalten und Wechseln mehrerer Konten in der Codex-Desktop-App.

## Funktionen

- Beliebig viele Konten hinzufügen und lokal verwalten
- Kontolimits mit der von Codex gemeldeten Dauer anzeigen und ältere Daten als veraltet markieren
- Automatischer Kontowechsel bei tiefem Restlimit
- ChatGPT vollständig beenden und mit dem gewählten Konto neu starten
- Kontonamen aus der lokalen Anmeldung anzeigen
- Kontodaten mit Windows-DPAPI verschlüsseln
- Notfall-Schalter zum Abbrechen eines Wechsels und Ausschalten von Auto-Swap
- Aufgabenrouter mit automatischer oder manueller Qualitäts-/Denkstufenwahl aus dem Live-Modellkatalog
- Wiederverwendbare Einstufung für einen schnelleren Start ohne doppelten Klassifikationsaufruf
- Direkter Aufgabenrouter-Einstieg im Tray-Menü mit klaren Lauf-, Abbruch-, Eingabe- und Kontowechselstatus

## Sicherer Wechselablauf

Die App hält Kontodaten lokal verschlüsselt und führt den Wechsel in einem klaren Ablauf aus.

```mermaid
flowchart LR
    A["Konto auswählen"] --> B["Codex Desktop beenden"]
    B --> C["auth.json atomar ersetzen"]
    C --> D["Codex Desktop neu starten"]
    E["Lokale Kontodaten<br/>Windows DPAPI"] --> C
```

## Installation

Der [Windows-Kandidat v1.6.0](https://github.com/Momik-jpg/Codex-Simple-Accounts/releases/tag/v1.6.0) ist **nicht codesigniert**. Die Abnahme der Desktop-Oberfläche und des Kontowechsels auf Windows 11 ist noch offen. Für eine erste Beurteilung genügen Quellcode, [CI](https://github.com/Momik-jpg/Codex-Simple-Accounts/actions) und die [Änderung zur Wiederherstellung beschädigter Einstellungen](https://github.com/Momik-jpg/Codex-Simple-Accounts/pull/4).

**Quell-Build und Release nicht verwechseln.** `build.ps1` baut aus diesem Quellstand Version **1.5.5**, nicht das veröffentlichte Paket **v1.6.0**. Teste den lokalen Build nur in einem leeren Windows-Testprofil oder einer VM. Installiere ihn nicht über eine bestehende v1.6.0-Installation: Dieser Downgrade wurde nicht geprüft.

Wenn du den Kandidaten bewusst testest:

1. Lade `Codex-Konten-Installer.exe` und `SHA256SUMS.txt` aus den Assets **desselben Releases**. Verwende nicht die ältere Datei mit `previous-` im Namen.
2. Vergleiche den ausgegebenen Hash mit dem Eintrag für genau diese Datei in `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\Codex-Konten-Installer.exe -Algorithm SHA256
   ```

3. Bei abweichender Prüfsumme nicht ausführen. Ein übereinstimmender Hash bestätigt die Datei, ersetzt aber weder Codesignatur noch Abnahme. Teste nach den [offenen Windows-Prüfpunkten](https://github.com/Momik-jpg/Codex-Simple-Accounts/issues/6).

**Archiviertes Paket nur zum Vergleichen:** Wenn du `Codex-Konten-Installer-previous-92877fe.exe` prüfst, berechne den Hash genau dieser Datei und vergleiche ihn mit dem ersten Wert in `SHA256SUMS-previous-92877fe.txt`. Der Dateiname innerhalb der alten Prüfsummendatei ist noch `Codex-Konten-Installer.exe`; er bezeichnet nicht den gleichnamigen aktuellen Kandidaten.

Die [Installerprüfung vom 8. Dezember 2026](https://github.com/Momik-jpg/Codex-Simple-Accounts/actions/runs/48059113136) bestand auf einer frischen Windows-Server-2025-VM mit Testdaten. Sie prüfte die Neuinstallation von v1.6.0, das Upgrade von v1.5.5, die Deinstallation und die erneute Installation. Dabei blieben die Testdaten erhalten, und die Deinstallation entfernte den Autostart.

Voraussetzungen für die App: Windows 10 oder 11 und Codex Desktop.

## Sicherheit

- Kontodaten bleiben lokal und werden mit Windows-DPAPI für den aktuellen Benutzer verschlüsselt.
- Kann Windows eine gespeicherte Kontodatei nicht lesen, bleibt der Eintrag mit «Kontodaten nicht lesbar» sichtbar. Die App lässt die Datei unverändert, lädt die anderen Konten weiter und bietet «Neu anmelden» an.
- Die App verwendet keinen eigenen WebSocket-Proxy und öffnet keinen Netzwerk-Port.
- Beim Wechsel wird `~/.codex/auth.json` atomar durch die ausgewählte lokale Anmeldung ersetzt.
- Der Quellcode enthält keine Kontodaten oder Zugangsschlüssel.

Die Prüfsumme für den veröffentlichten Installer steht in dessen GitHub-Release. Prüfsummen aus lokalen Build-Notizen können zu einem anderen Kandidaten gehören.

## Selber bauen

Voraussetzungen:

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) für den aktuellen Quellstand. Diese Umstellung verändert den bereits veröffentlichten Windows-Kandidaten nicht.
- Inno Setup 6

```powershell
.\build.ps1
```

Der Installer wird unter `artifacts/installer/Codex-Konten-Installer.exe` erstellt. Verwende `build.ps1`: Jeder Build packt nur Dateien aus einem neuen Zwischenordner; frühere Publish-Dateien bleiben unberührt. Der vollständige Installer ersetzt eine vorhandene Datei unter `artifacts/installer` erst nach erfolgreicher Kompilierung. Vor dem Ersetzen prüft der Build den Windows-EXE-Kopf und die von Inno Setup deklarierte Mindestlänge der eingebetteten Installationsdaten. Das startet den Installer nicht. Der Build vergleicht danach den SHA-256-Wert der Zieldatei mit dem kompilierten Installer und gibt ihn aus. Das prüft die Dateiübernahme, nicht die Signatur oder Installation.

## Tests

```powershell
dotnet test .\CodexAccountTray.sln -c Release
```

## Hinweis

Dieses Projekt ist ein unabhängiges Hilfsprogramm und nicht mit OpenAI verbunden oder von OpenAI unterstützt.


## Lizenz

MIT – siehe [LICENSE](LICENSE).

## Windows-Abnahme dokumentieren

Verwende für die Abnahme einen separaten Windows-Benutzer oder eine frische VM
und arbeite die [offenen Prüfpunkte](https://github.com/Momik-jpg/Codex-Simple-Accounts/issues/6)
mit dafür vorgesehenen Testkonten ab. Nutze für Berichte diese Vorlage:

- Windows-Version und Build
- Codex-Desktop-Version
- App-Version, Herkunft des Installers und Ergebnis der Prüfsummenprüfung
- Art des Durchlaufs (Neuinstallation, Upgrade oder Quell-Build)
- Anfangszustand (leeres Profil oder vorbereitete Testdaten)
- Prüfschritt mit erwartetem und beobachtetem Ergebnis
- Ergebnis (bestanden, fehlgeschlagen oder nicht geprüft)
- Bei Abweichungen eine kurze Schrittfolge und gegebenenfalls einen bereinigten Screenshot

Authentifizierungsdateien, Kontotokens und persönliche E-Mail-Adressen gehören
nicht in den Bericht. Ein erfolgreicher Installertest und ein erfolgreicher
Kontowechsel werden getrennt erfasst.
