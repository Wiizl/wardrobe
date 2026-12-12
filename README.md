# wardrobe
Wardrobe management – .NET 10 MAUI Android app ("Hanger Management") with an optional backup API.

## Build / run
```
dotnet build Wardrobe.slnx
dotnet build app/Wardrobe.csproj -t:Run -f net10.0-android   # deploy to running emulator/device
```
The backup API is in `server/` – see `server/README.md`.

## Structure (app/)
- `Models/` – `WardrobeDefinition` (shelf layout as a tree of splits), `ClothingItem`, `ClothingTypes` (grouped type list),
  `WardrobeData` (JSON root, also holds the color scheme).
- `Services/WardrobeStore.cs` – loads/saves the single JSON file (`<AppData>/wardrobe.json`), images in `<AppData>/images/`.
- `Services/CloudSync.cs` – login and backup/restore against the API.
- `Services/ColorSchemes.cs` – red (default) or system color scheme; palette in `Resources/Styles/Colors.xaml`.
- `Services/DefaultWardrobes.cs` – the wardrobes created on first start and the template for new ones.
- `Controls/` – custom controls (wardrobe drawing, chips, bottom sheet, switches...).
- `Pages/` – wardrobe, shelf, item editor, wardrobe layout editor, search, backup.
- `Platforms/Android/Updates/` – update check: asks Google Play (In-App Updates API) about once an hour in the background
  and notifies when a new version is out, and shows Play's update screen when the app is opened.
  Works only for installs from Play, not debug builds.
