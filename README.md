# lumo

Hulpprogramma's voor Lumo: kleine tools die het werken met Lumo op het lokale
bestandssysteem ondersteunen.

## Tools/Filesystem (`fs`)

`fs` is een console-tool die base64-gecodeerde gegevens naar bestanden
wegschrijft. Lumo kan er elk bestandstype zonder ontsnappingsproblemen mee
schrijven: de inhoud wordt in het geheugen als base64 gebouwd en door `fs`
gedecodeerd op schijf gezet.

### Parameters

| Parameter | Functie |
|-----------|---------|
| `-f <bestand>` | Doelbestand, met optionele submappen ten opzichte van de locatie van `fs.exe`. Rooted paden en escapades boven de map van de exe worden geweigerd. |
| `-d <base64>` | Decodeer de base64-data en schrijf hem in een keer naar het bestand. |
| `-p <base64-chunk>` | Plak een base64-chunk (veelvoud van 4 tekens) in het stagingbestand `<bestand>.part`; voor data die niet op één commandoregel past (cmd-limiet circa 8191 tekens). |
| `-c` | Commit: decodeer het stagingbestand, schrijf het resultaat naar het doelbestand en verwijder het stagingbestand. |
| `-r` | Reset: verwijder het stagingbestand zodat je opnieuw kunt beginnen. |
| `-x` | Verwijder het bestand. Standaard gaat het naar de Windows-prullenbak. |
| `-b` | Optionele vlag bij `-c` en `-x`: volg eerst de Gandalf-backupcyclus (backup in de submap `backup` met postfix `jjjj-mm-dd_uumm`, maximaal 3 oudere versies, oudste eraan) en verwijder bij `-x -b` daarna het bestand definitief. |

Elke schrijfactie wordt geverifieerd: het bestand op schijf moet exact net
zoveel bytes bevatten als er gedecodeerd zijn; anders volgt een foutmelding.

### Bouwen

```
dotnet publish Filesystem -c Release /p:PublishProfile=FolderProfile
```

Levert een self-contained single-file `fs.exe` voor win-x64 (dotnet 10).
