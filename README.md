<div align="center">

<img src="docs/logo.png" width="120" alt="Tre pallini colorati: rosso, giallo e blu">

# Etichette

**Etichette colorate per file e cartelle su Windows, come nel Finder del Mac.**

![Windows 11](https://img.shields.io/badge/Windows-11-0A84FF)
![.NET Framework 4.x](https://img.shields.io/badge/.NET%20Framework-4.x-BF5AF2)
![C#](https://img.shields.io/badge/C%23-WinForms-30C04F)

</div>

![Cartelle colorate in Esplora file, con i pallini delle etichette nell'angolo](docs/cartelle.png)

Dai un colore alle cartelle importanti e le riconosci subito in Esplora file.
Ogni cartella prende il colore dell'ultima etichetta aggiunta e mostra un pallino per ciascuna delle sue etichette.

## Cosa fa

### Etichette dal tasto destro

<img src="docs/menu.png" align="right" width="231" alt="Menu Etichette con la spunta su Rosso, Giallo e Blu">

Fai clic destro su uno o più elementi e scegli il colore:

- le etichette attive hanno la **spunta nel pallino**;
- un clic aggiunge l'etichetta, un altro clic la toglie;
- con più elementi selezionati, il colore si applica a tutti.

Su Windows 11 la voce è in **Mostra altre opzioni**. Con **Maiusc + tasto destro** ci arrivi subito.

<br clear="right">

### Tutto in una finestra

![Finestra di Etichette con l'elenco degli elementi e i colori a sinistra](docs/finestra.png)

- Filtra per colore o cerca per nome.
- Trascina file e cartelle su un colore per etichettarli.
- Assegna i colori alla selezione con <kbd>Ctrl</kbd> + <kbd>1</kbd>…<kbd>7</kbd>.
- Rinomina le etichette: "Rosso" può diventare "Urgente" (tasto destro sul colore).

### Sempre pronta

L'app si avvia con Windows e resta vicino all'orologio. Le etichette seguono file e cartelle anche quando li
rinomini o li sposti su dischi NTFS. Dopo uno spostamento, **Cerca etichette in una cartella…** li riporta nell'elenco.

## Installazione

1. Scarica lo zip dall'[**ultima versione**](https://github.com/dsaldamarco/Etichette/releases/latest).
2. Estrailo tutto in una cartella e apri `Etichette.exe`.
3. Scegli **Sì** per installarla. Non servono permessi di amministratore.

L'app non è firmata, quindi Windows potrebbe mostrare un avviso al primo avvio.

Per toglierla vai in **Impostazioni › App**: puoi anche far tornare le cartelle al colore normale.

<details>
<summary><b>Compilarla dal codice</b></summary>

<br>

Basta Windows a 64 bit: lo script usa il compilatore C# già incluso nel sistema.

```powershell
git clone https://github.com/dsaldamarco/Etichette.git
cd Etichette
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\Etichette.exe
```

Con `-Zip` crea anche lo zip da pubblicare, nella cartella `dist`.

</details>

## Limiti

- **I file non cambiano aspetto in Esplora file.** Windows non permette di cambiare l'icona di un singolo file né di
  disegnare accanto al nome. L'etichetta di un file si vede nel menu del tasto destro e nella finestra dell'app.
- **Fuori dai dischi NTFS** (per esempio molte chiavette USB) le etichette restano solo nell'elenco dell'app e non
  seguono i file spostati.

## Dettagli tecnici

<details>
<summary><b>Dove vengono salvati i dati</b></summary>

<br>

| Cosa | Dove |
|---|---|
| Etichette di un elemento | Stream NTFS alternativo `:Etichette.Tags` |
| Elenco degli elementi | `%LOCALAPPDATA%\Etichette\indice.tsv` |
| Colore delle cartelle | `desktop.ini` della cartella; lo stato originale viene ripristinato quando togli le etichette |
| Icone generate | `%LOCALAPPDATA%\Etichette\icone` |
| Menu del tasto destro | Estensione COM registrata in `HKCU\Software\Classes` |
| Registro errori | `%LOCALAPPDATA%\Etichette\errori.log` |

</details>

<details>
<summary><b>Riga di comando</b></summary>

<br>

```powershell
Etichette.exe --add rosso "C:\Percorso\Cartella"      # aggiunge un'etichetta
Etichette.exe --remove rosso "C:\Percorso\Cartella"   # la toglie
Etichette.exe --toggle blu "C:\Percorso\file.txt"     # la aggiunge o la toglie
Etichette.exe --clear "C:\Percorso\file.txt"          # toglie tutte le etichette
Etichette.exe --get "C:\Percorso\file.txt"            # mostra le etichette
```

Colori: `rosso`, `arancione`, `giallo`, `verde`, `blu`, `viola`, `grigio`.

</details>

<details>
<summary><b>Struttura del codice</b></summary>

<br>

| File | Contenuto |
|---|---|
| `src/Core.cs` | Salvataggio delle etichette, cartelle colorate, icone, registrazione del menu |
| `src/MainForm.cs` | Finestra principale e icona vicino all'orologio |
| `src/Program.cs` | Avvio e riga di comando |
| `src/Installer.cs` | Installazione, avvio con Windows, disinstallazione |
| `src/shell/ShellExt.cs` | Menu del tasto destro con le spunte |

</details>
