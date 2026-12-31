# S-PDF Note

**English** · [Italiano](#italiano)

S-PDF Note is a free PDF editor for Windows 10/11, designed for the pen (Surface Pen and similar) and also comfortable with mouse, keyboard and touch.

- Handwriting with pressure: ballpoint, fountain pen, pencil with grain, marker, highlighter, straight lines, eraser, lasso
- Annotations that stay editable: text highlight/underline/strikeout, sticky notes, text boxes, shapes, stamps, graphic signatures, measurements on scale drawings
- Pages: rotate, move (also by dragging thumbnails), duplicate, copy/paste between tabs, insert, extract, split, merge, flatten
- Notebooks (blank, lined, squared, dotted) with infinite pages
- Search in PDF text and in handwriting, handwriting-to-text, OCR for scans (Windows engines)
- Opens signed `.p7m` files; incremental save that keeps digital signatures valid
- Tabs, side-by-side view, presentation mode with laser pointer, share to Teams/WhatsApp/mail, print, compress, password protection
- Interface in English, Italian, Spanish, French and German

Annotations are saved as standard PDF annotations with appearance streams, so they are visible in every PDF reader.

![Annotations](docs/screenshots/en/en-1-annotazioni.png)

![Notebook](docs/screenshots/en/en-2-quaderno.png)

### Download

- Microsoft Store: *S-PDF Note*
- Installer: see the *Releases* page of this repository

### Build

Requirements: Windows, .NET 10 SDK. Optional: Inno Setup 6 (installer), Windows SDK `makeappx`/`makepri` (MSIX package).

```
dotnet build S-PDF.sln -c Release
```

The executable is `src\SPdf.App\bin\Release\...\S-PDF-Note.exe`.
`installer\S-PDF.iss` builds the installer; `msix\` contains the Store package manifest and images.
UI translations are in `src\SPdf.App\Lingue\*.json` (key = Italian text).

### Projects

| Project | Content |
| --- | --- |
| `SPdf.Core` | models (annotations, ink, settings), localization |
| `SPdf.Rendering` | page rendering and text with PDFium |
| `SPdf.Writer` | saving, page operations, signatures with iText |
| `SPdf.App` | WPF application |

### License

Copyright © Stefano C.

S-PDF Note is free software: you can redistribute it and/or modify it under the terms of the
**GNU Affero General Public License v3** (see `LICENSE`).

Third-party components: iText Core (AGPL-3.0), PDFium (BSD-3-Clause / Apache-2.0),
Bouncy Castle (MIT), CommunityToolkit.Mvvm (MIT).

---

## Italiano

S-PDF Note è un editor PDF gratuito per Windows 10/11, pensato per la penna (Surface Pen e simili) e comodo anche con mouse, tastiera e dita.

- Scrittura a mano con pressione: penna a sfera, stilografica, matita con grana, pennarello, evidenziatore, linee dritte, gomma, lazo
- Annotazioni che restano modificabili: evidenziazione/sottolineatura/barratura del testo, note adesive, caselle di testo, forme, timbri, firme grafiche, misure su disegni in scala
- Pagine: ruota, sposta (anche trascinando le miniature), duplica, copia/incolla tra schede, inserisci, estrai, dividi, unisci, appiattisci
- Quaderni (bianco, righe, quadretti, puntini) con pagine infinite
- Ricerca nel testo del PDF e nella scrittura a mano, conversione in testo, OCR delle scansioni (motori di Windows)
- Apertura dei file firmati `.p7m`; salvataggio incrementale che non invalida le firme digitali
- Schede, documenti affiancati, presentazione con puntatore laser, condivisione su Teams/WhatsApp/posta, stampa, compressione, protezione con password
- Interfaccia in italiano, inglese, spagnolo, francese e tedesco

Le annotazioni sono salvate come annotazioni PDF standard con aspetto grafico: si vedono in tutti i lettori PDF.

### Compilare

Requisiti: Windows, .NET 10 SDK. Facoltativi: Inno Setup 6 (installer), `makeappx`/`makepri` del Windows SDK (pacchetto MSIX).

```
dotnet build S-PDF.sln -c Release
```

Le traduzioni dell'interfaccia sono in `src\SPdf.App\Lingue\*.json` (chiave = testo italiano).

### Licenza

Copyright © Stefano C. — software libero distribuito con licenza **GNU Affero General Public License v3** (vedi `LICENSE`).
