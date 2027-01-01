using Falcam.Core.Files;
using Falcam.Core.Setup;

namespace Falcam.Core.Library;

/// <summary>A view the user saved, whichever aircraft uses it.</summary>
/// <param name="Id">Never changes, and names its picture.</param>
/// <param name="Name">The user's name for it. BMS never sees it.</param>
/// <param name="Category">The user's category, or empty for none.</param>
/// <param name="View">The numbers.</param>
/// <param name="Aircraft">The aircraft file it was framed on, without extension.</param>
/// <param name="Changed">When it was last changed.</param>
/// <param name="Setup">How the aircraft was shown when it was framed, or null for one saved before FalCam kept that.</param>
public sealed record SavedView(Guid Id, string Name, string Category, BmsView View, string Aircraft, DateTimeOffset Changed,
                               AircraftSetup? Setup = null);
