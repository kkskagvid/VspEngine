# UAssets v2

## Offline import

Build the .NET 10 x64 tool. Mesh decoding uses AssimpNet from NuGet. Image, audio and video decoding requires `ffmpeg` and `ffprobe` on PATH. The runtime needs none of these decoders.

```powershell
dotnet run --project Engine/Source/Programs/BuildTool/BuildTool.csproj -c Release -- import --assets Assembly/Assets --verbose
```

Use `--dry-run` to decode and compare without writing. The importer appends `.uassets` to the full source filename. Keep the package with its source when moving or renaming it to preserve the GUID. Reimport keeps existing IDs, settings and dependency entries. A failed decode leaves the last good file in place. A corrupt or unsupported package fails validation. There is no v1 reader.

| Resource | Source examples | Decoded representation |
| --- | --- | --- |
| Texture | PNG, JPEG, BMP, TGA | One RGBA8 level with straight alpha |
| Video | MP4, MOV, WebM, AVI | Contiguous RGBA8 frames. Frame offsets are relative to the pixel data. Timing is in seconds. Where DTS is unavailable, it takes the presentation time. |
| Audio | WAV, MP3, Ogg, FLAC | Signed 16-bit little-endian interleaved PCM with source sample rate and channel layout |
| Text | TXT, YAML, JSON, script and shader sources | UTF-8 without BOM. Original line endings and inline markup remain in the text. |
| Scene | .sceneasset, .assets of kind Scene | UTF-8 scene document with parent record indices, transforms and components |
| Reference | Files awaiting import and sources without a decoder | GUID, source type, importer settings and dependencies. No source bytes. |
| Mesh | OBJ, FBX, glTF, GLB, DAE, Blend | Triangle lists with world transforms baked into the vertices, followed by unsigned 32-bit indices |

Files without a decoder receive a Reference package. Hidden and temporary files, existing packages and legacy .meta files are excluded from directory imports. The importer and loader buffer complete files in memory. Decoded videos must fit in a managed byte array, including the descriptor and tables.

## Runtime

```csharp
using VspEngine.Assets;

string message = UAssets.Load("Assets/message.txt.uassets").ReadText();
var samples = UAssets.Load("Assets/sound.wav.uassets").ReadAudio();
var video = UAssets.Load("Assets/movie.mp4.uassets").ReadVideo();
var firstFrame = video.Frame(0);
UAssets.Load("Assets/level.sceneasset.uassets").InstantiateScene(replaceExisting: true);

// With the graphics backend initialized, keep these alive through the draw.
using var texture = UAssets.Load("Assets/pixel.png.uassets").CreateTexture();
var mesh = UAssets.Load("Assets/triangle.obj.uassets").ReadMesh();
using var buffers = mesh.CreateGpuBuffers();
```

Use `ReadTexture()` for CPU pixels and `mesh.CreateMesh(name)` for a scene mesh. The scene mesh and its serialized geometry use positions, normals, UV0 and triangles. Direct GPU uploads retain tangents and vertex colors. The descriptor also stores submeshes, material slots, bounds, units, winding, additional UV channels, node and skeleton records, sparse skin influences, morph targets, blend shape names and the base LOD. Animation playback and LOD generation are outside the importer.

BuildTool writes the imported packages. Read them with `UAssets.ReadAll(path)` or select one with `UAssets.Load(path, id)`. Dependencies describe required or optional references and load order. Callers resolve external IDs. The native `Resource::LoadUAssets` returns the metadata, descriptors, data and dependencies. Native root discovery retains only index information.

## Editor

Use **GameObject** to add an object and **Edit → Delete Selection** to remove it. In the Inspector, choose a built-in or imported mesh under **Mesh Filter** and a compiled forward shader under **Mesh Renderer**. **Attach Script** lists concrete script types from the configured game assembly. Attached scripts run during play.

The Editor scans `Assembly/Assets` at startup and watches it recursively. When launched from `Engine/Binaries/<configuration>`, it resolves `paths.sourceDirectory` from the workspace root and `paths.assetDirectory` from that source project. Scene saves, mesh lookups and manual imports use the same directory. An absolute asset path takes precedence. A standalone run without the source project uses its local Assets directory.

The Editor updates Project and Inspector after changes. It creates a lightweight `.uassets` sidecar only for a source without one. A Reference descriptor contains `format` set to `Reference` and `assetType` set to the logical type in the YAML metadata. The source is the adjacent file with the final `.uassets` suffix removed. A successful import of a supported file replaces the Reference with a decoded package under the same GUID. **Project → Refresh** runs the full importer. Selecting a new or modified mesh in the Inspector imports that mesh on demand.

Use `UAssets.Load(path).ReadReference()` to read a Reference. Use `AssetDatabase.Resolve(EditorApplication.ProjectAssetsSnapshot, id)` in the editor to find a source by GUID. A missing or ambiguous ID returns null. Imported meshes in scenes store their GUID and a relative path hint. Existing path-only scenes remain readable.

Keep the sidecar with its source when moving files while the editor is closed or when copying between projects. The editor follows rename events within the watched directory when the destination has no sidecar. It leaves orphaned packages on disk after external deletion. Git ignores generated sidecars such as `mesh.obj.uassets`. Keep them separately to share GUIDs across checkouts. Standalone scenes such as `Level.uassets` can be committed directly.

Use **File → New Scene** or **Save Scene As** to choose a name in the selected Project folder. Entering `Level` creates a single `Level.uassets` file containing the scene document, GUID and metadata. Double-click it in Project and confirm to open it. **Ctrl+S** updates the active package and preserves its GUID. Existing `.assets` and `.sceneasset` files still open and save with their sidecars. The project default stays unchanged. **File → Reload Scene** restores objects, materials and scripts. Script references store the full type name and enabled state.

## Binary layout

All numbers are little-endian. All file offsets are absolute. GUIDs use the 16 bytes from `Guid.ToByteArray()`. CRC-32 uses the reflected IEEE polynomial, initial and final XOR of 0xffffffff. The file CRC covers all bytes with the checksum field set to zero. Each asset CRC covers its descriptor and data.

| Section | Layout in storage order |
| --- | --- |
| Header, 48 bytes | `UASSETS\0` (8 bytes), version 2, endian marker 0x01020304, alignment 16, platform 0 (portable), asset count, file CRC, dependency offset (u64), dependency count, reserved zero |
| Asset table, 64 bytes per entry | GUID, resource type, CRC, payload offset (u64), payload length (u64), metadata offset (u64), metadata size, descriptor size, first dependency index, dependency count |
| Metadata | Contiguous UTF-8 YAML mappings in table order |
| Payloads | Each starts on a 16-byte boundary. UTF-8 JSON descriptor followed by the logical data. Length excludes alignment padding. |
| Dependencies, 24 bytes each | Table starts on a 16-byte boundary. Each entry holds a GUID, type (1 required, 2 optional) and nonnegative signed load order. |

Unmarked integer fields use u32. Resource type IDs 1–7 are Mesh, Texture, Audio, Video, Scene, Text and Reference respectively. A Reference payload contains only the descriptor. Mesh vertices contain 16 float32 values in 64 bytes. Byte offsets are 0 for position, 12 for normal, 24 for tangent including handedness, 40 for UV0 and 48 for RGBA color. The index offset is relative to the vertex data.

## Verification

After a Debug build through BuildTool, use `pwsh -File Engine/Source/Tests/EditorRegression/RunUAssets.ps1 -EditorSceneOnly` to check only scene creation and loading through the Editor. The full suite can be run from the project root.

```powershell
./Engine/Binaries/Debug/EditorRegression.exe
pwsh -File Engine/Source/Tests/EditorRegression/RunUAssets.ps1
```

The integration test stages an isolated copy under `Engine/Intermediate`, generates fixtures, checks reimport and launches a hidden Vulkan host. Logs and the saved scene remain in that directory for inspection.
