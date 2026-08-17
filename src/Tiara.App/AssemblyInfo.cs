using System.Runtime.CompilerServices;
using System.Windows;

// Step 21: the committed benchmark harness (tools/Tiara.Bench) measures the internal
// hot paths (BoardControl.TileAt) that the tests cover via the public surface.
[assembly:InternalsVisibleTo("Tiara.Bench")]

[assembly:ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]
