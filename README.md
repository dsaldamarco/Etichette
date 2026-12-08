# Etichette

Etichette colorate per file e cartelle in Windows, come quelle del Finder di macOS.

- **7 etichette** (rosso, arancione, giallo, verde, blu, viola, grigio), rinominabili; più etichette per elemento.
- **Cartelle colorate** in Esplora file, con i pallini di tutte le etichette nell'angolo dell'icona.
- **Menu del tasto destro** in Esplora file: le etichette attive hanno la spunta nel pallino, un clic aggiunge o toglie.
  Su Windows 11 si trova in "Mostra altre opzioni" (o Maiusc + tasto destro).
- **Finestra** con l'elenco degli elementi per etichetta, ricerca per nome, trascinamento di file sui colori.
- **Si avvia con Windows** ridotta a icona vicino all'orologio.

## Compilare

Serve solo Windows (usa il compilatore C# del .NET Framework 4.x già incluso nel sistema):

```powershell
.\build.ps1
```

Crea `Etichette.exe` e `Etichette.Shell.dll`. Avviando `Etichette.exe` l'app propone di installarsi
(per l'utente corrente, senza permessi di amministratore) in `%LOCALAPPDATA%\Programs\Etichette`.
Si disinstalla da Impostazioni › App.

## Come funziona

| Cosa | Dove |
|---|---|
| Etichette di un file/cartella | stream NTFS alternativo `:Etichette.Tags` (segue il file se lo sposti o rinomini) |
| Elenco degli elementi etichettati | `%LOCALAPPDATA%\Etichette\indice.tsv` |
| Colore delle cartelle | `desktop.ini` della cartella (`IconResource`); lo stato originale è salvato nella sezione `[Etichette]` e ripristinato quando togli le etichette |
| Icone generate | `%LOCALAPPDATA%\Etichette\icone` |
| Menu del tasto destro | gestore COM `Etichette.Shell.*.dll` registrato in `HKCU\Software\Classes` |
| Errori | `%LOCALAPPDATA%\Etichette\errori.log` |

### Codice

- `src/Core.cs` – archiviazione etichette, cartelle colorate, icone, registrazione del menu
- `src/MainForm.cs` – finestra principale e icona vicino all'orologio
- `src/Program.cs` – avvio e comandi da riga di comando (`--add`, `--remove`, `--toggle`, `--clear`, `--get`, …)
- `src/Installer.cs` – installazione, avvio con Windows, disinstallazione
- `src/shell/ShellExt.cs` – menu del tasto destro con le spunte (caricato da Esplora file)

## Limiti

Esplora file non permette di disegnare pallini accanto al nome né di cambiare l'icona di un singolo file:
il colore e i pallini si vedono sulle **cartelle**; per i **file** l'etichetta si vede nella finestra di Etichette.
