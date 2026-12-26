# Discovery-to-capture integration matrix

Use a disposable Unity project with the local XFAM package installed. The
fixture creates a saved scene and profile, builds a Development Player, and
imports its real device report through the Editor storage and scoring methods.
It exercises two structures: a persistent UnityEvent between separate objects
and an instrumented direct method. It renames the bound objects after
discovery and approves a configured check derived from the discovered hand-off.

A run requires stable bindings on the generated checks, all three prepared
checks, actual event and method evidence, three rendered frames from the
requested pipeline, and a matching capture token and procedure snapshot. The
imported approved procedure must earn full credit. The import also checks
that the window switches from Run Test to Report, selects the Device source
and clears the old history selection. This checks window state in batch
mode. Inspect the rendered layout separately in the Editor. The fixture drives gameplay
calls directly. The pipeline assertion checks frame count, dimensions and
pipeline identity, and rejects any near-uniform frame. Input delivery and
visual quality against an approved reference are outside its assertions.

## Windows Development Player

Run Run-WindowsMatrix.ps1 with the Unity executable, a disposable project,
and an output directory. For example, from this directory:

    ./Run-WindowsMatrix.ps1 -Unity 'C:/path/to/Unity.exe' -Project 'D:/scratch/UnityFixture' -Output 'D:/scratch/XfamRuns' -Pipelines @('builtin', 'Assets/TestURP.asset', 'Assets/TestHDRP.asset')

Pipeline paths are relative to the Unity project. The assets and their renderer
configurations must already work in the project. Omit the Pipelines argument
to run Built-in alone. Use a graphics-capable Windows desktop session and
keep the player window visible while sampling. Each case
writes build, player, and import logs, the player packet, and its imported
verdict JSON to its own output directory.

## Android Development Player

Copy the four runtime C# files and the Editor folder into a subfolder of
Assets in the disposable project. Run Unity in batch mode with
-buildTarget Android -executeMethod DiscoveryCaptureMatrix.Build. Pass a
separate absolute output directory as -xfamOutput for each configuration.
For Built-in, pass -xfamPipeline builtin. For URP, pass -xfamPipeline
Assets/TestURP.asset, using a saved URP asset with a configured renderer.
Add -xfamAndroidX64 for an x86-64 emulator. Set the appropriate ABI in the
fixture project for a physical device.

Install and launch DiscoveryCapture.apk. Dismiss the emulator's fullscreen tutorial if it takes focus from the fixture. The fixture app uses
com.simulationfidelity.discoveryfixture. Retrieve the completed JSON named in
the XFAM device gameplay report log message. The capture token is on the
second line of fixture.txt. Run Unity on the same project with
-executeMethod DiscoveryCaptureMatrix.Import, the original -xfamOutput, and
-xfamReport pointing to the retrieved JSON. Keep emulator and physical
device results separate.
