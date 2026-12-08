# CODING-STANDARDS.md

## 1. Scope and Path Conventions

- This standard applies to all C++ (C++20) and C# code, tests, build scripts, and tooling configurations under `Engine/Source`.
- Paths in this document use `/`; on Windows, `\` is equivalent. For example, `Engine/Source/Tests` is equivalent to `Engine\Source\Tests`.
- Code that violates this standard **MUST NOT** be merged.
- In the naming rules, "fields" include: class/struct member fields, static fields, and constant fields.
  "Function-local variables" include: local variables, parameters, `out`/`ref` parameters, and local function parameters.

---

## 2. Naming Conventions

### 2.1 Summary Table

| Element | Rule | Example |
|---|---|---|
| Functions, member functions, C# methods | **PascalCase** | `CalculateHash()`, `Initialize()` |
| Classes, structs, enums, namespaces | **PascalCase** | `Renderer`, `RenderMode`, `Engine.Renderer` |
| C# interfaces / C++ interface classes | `I` + PascalCase | `IRenderer` |
| Properties, events | **PascalCase** | `FrameCount`, `OnFrameRendered` |
| Class member fields | `m_` + type prefix + PascalCase description | `m_iFrameCount`, `m_sDeviceName` |
| Static fields | `s_` + type prefix + PascalCase description | `s_bInitialized` |
| Constant fields / `constexpr` constants | `k_` + type prefix + PascalCase description | `k_iMaxRetries` |
| Function-local variables, parameters | type prefix + PascalCase description | `iRetryCount`, `pDevice`, `sName` |
| C++ macros | ALL_CAPS_WITH_UNDERSCORES, project prefix | `ENGINE_RENDERER_MAX_RETRIES` |
| Generic type parameters | `T` or `T` + PascalCase | `T`, `TKey` |
| File names | Match the primary type, PascalCase | `Renderer.cpp`, `Renderer.cs` |

> Type prefixes are lowercase, and the description part is PascalCase. Correct: `m_iFrameCount`; incorrect: `m_IFrameCount`, `m_frameCount`.

### 2.2 Hungarian Notation Type Prefix Table

Type prefixes express only the "kind" and do not repeat the concrete type; the concrete type is determined by the declaration.

| Prefix | Meaning |
|---|---|
| `b` | `bool` |
| `i` | signed integer |
| `u` | unsigned integer |
| `f` | single-precision floating point |
| `d` | double-precision floating point |
| `c` | character |
| `s` | string |
| `p` | pointer (C++) / reference-type instance (C#) |
| `r` | reference (C++) |
| `v` | container, collection, array |
| `e` | enum |
| `h` | handle, resource handle |
| `fn` | delegate, function object (C#/C++) |

- New prefixes **MUST** first update this document and be unified across the entire project. They must not be privately defined within a single module.
- Meaningless abbreviations are prohibited; the description part must express purpose.

### 2.3 Examples

C++:

```cpp
namespace Engine::Renderer
{
    class Renderer
    {
    public:
        void Initialize();
        int GetFrameCount() const;

    private:
        int m_iFrameCount = 0;
        std::string m_sDeviceName;
        RenderDevice* m_pDevice = nullptr;
        static bool s_bInitialized;
        static constexpr int k_iMaxRetries = 3;
    };

    void Renderer::Initialize()
    {
        int iRetryCount = 0;
        auto* pDevice = CreateDevice();
    }
}
```

C#:

```csharp
namespace Engine.Renderer
{
    public interface IRenderer
    {
        void Initialize();
        int FrameCount { get; }
    }

    public sealed class Renderer : IRenderer
    {
        private int m_iFrameCount;
        private string m_sDeviceName;
        private static bool s_bInitialized;
        private const int k_iMaxRetries = 3;

        public int FrameCount => m_iFrameCount;

        public void Initialize()
        {
            int iRetryCount = 0;
            object pDevice = CreateDevice();
        }
    }
}
```

- C# auto-properties use PascalCase; their compiler-generated backing fields are not visible and are not subject to the field-prefix rules.
- Constructors and destructors have the same name as the type, PascalCase.
- Using `_camelCase` or `camelCase` for fields or function-local variables is prohibited.

---

## 3. Test Code Standards

### 3.1 Test Directories

- All tests, including unit tests, integration tests, runtime `selftest`, self-test entry points, test helper code, test data, and test project files, **MUST** be placed in:

```text
Engine/Source/Tests/<module>/<test-content>/
```

- `<module>` must match the production source module directory; `<test-content>` uses PascalCase and describes the functionality under test.
- Examples:

```text
Engine/Source/Tests/Renderer/MaterialGraph/MaterialGraphTest.cpp
Engine/Source/Tests/Renderer/MaterialGraph/MaterialGraph.Tests.csproj
Engine/Source/Tests/Core/Container/ContainerTests.cs
Engine/Source/Tests/Core/Container/TestHelpers/
```

- Test file naming:
  - C++: `<test-content>Test.cpp`, `<test-content>Test.h` (for test-internal use only).
  - C#: `<test-content>Tests.cs`.
  - Test project: `<module>.<test-content>.Tests.csproj`.

### 3.2 Mandatory Prohibitions

- Production code directories (all directories under `Engine/Source` except `Tests`) **MUST NOT** contain:
  - test entry points such as `SelfTest()`, `RunSelfTest()`, `RunTests()`;
  - test framework references or test macros, such as `gtest`, `Catch2`, `NUnit`, `xUnit`, `TEST`, `TEST_F`;
  - runtime test code embedded via `#ifdef` / `#if DEBUG`.
- Test code **MUST NOT** be placed in production headers.
- Production build targets **MUST NOT** reference or link any target under `Engine/Source/Tests`.
- Test targets may link against production static libraries or reference production assemblies; production targets must not reverse-depend on tests.
- Compile-time contract assertions `static_assert` are not runtime `selftest` and may remain at the declaration site; however, they must not contain executable test entry points. If compile-time tests are organized as a test suite, they must also be placed in `Engine/Source/Tests/<module>/<test-content>/`.

### 3.3 CI Checks

CI **MUST** scan non-`Tests` directories under `Engine/Source` and fail if any of the following patterns are found:

```text
SelfTest|RunSelfTest|RunTests|gtest|Catch2|NUnit|xUnit|TEST_F|TEST\(
```

---

## 4. Intermediate Artifact Standards

### 4.1 Unified Output Directory

- All intermediate artifacts **MUST** be output to:

```text
Engine/Intermediate/
```

- This includes, but is not limited to: debug symbols, test intermediate files, test reports, static libraries, object files, precompiled headers, C# `bin/obj`, shader compilation outputs, generated code, and build caches.
- Recommended directory structure:

```text
Engine/Intermediate/<config>/<platform>/<module>/
    Obj/
    Lib/
    Pdb/
    Shaders/
    Generated/
    CSharp/obj/
    CSharp/bin/
Engine/Intermediate/Tests/<config>/<platform>/<module>/<test-content>/
```

- Examples:

```text
Engine/Intermediate/Debug/Win64/Renderer/Obj/
Engine/Intermediate/Debug/Win64/Renderer/Lib/Renderer.lib
Engine/Intermediate/Debug/Win64/Renderer/Pdb/Renderer.pdb
Engine/Intermediate/Debug/Win64/Renderer/Shaders/Material.hlsl.cso
Engine/Intermediate/Tests/Debug/Win64/Renderer/MaterialGraph/
```

### 4.2 Mandatory Requirements

- The build system **MUST** provide a unified variable `INTERMEDIATE_DIR = Engine/Intermediate`, and all targets must explicitly use this path.
- C# projects **MUST** redirect `obj` and `bin` to `Engine/Intermediate` via `BaseIntermediateOutputPath`, `OutputPath`, and similar settings.
- Shader compilers, code generators, and test runners **MUST** explicitly configure their outputs to `Engine/Intermediate`.
- Final executable artifacts **MUST** be output to `Engine/Binaries/<config>/<platform>/` and must not be mixed with intermediate artifacts.
- `Engine/Intermediate/` **MUST** be ignored by `.gitignore` and must not be committed to version control.
- Cleanup scripts **MUST** delete only `Engine/Intermediate` and must not affect source code or final artifacts.

### 4.3 Mandatory Prohibitions

The following files **MUST NOT** appear in `Engine/Source`, the repository root, or any directory other than `Engine/Intermediate`:

```text
*.obj  *.o  *.pdb  *.lib  *.a  *.ilk  *.exp
*.cso  *.spv  *.dxil
bin/  obj/
```

---

## 5. C++ Error Reporting and Logging

### 5.1 Mandatory Rules

- C++ functions **MUST NOT** report errors by writing error text into output parameters.  
  This includes, but is not limited to:
  - `String& outErrorText`
  - `std::string& outError`
  - `std::string* outError`
  - `char* errorBuffer`
  - any equivalent error-message output parameter.
- C++ functions **MUST** log error information inside the function at the point where the error is detected, using the project logging facility.
- C++ functions **MUST** return a status/result to the caller for control flow, such as `bool`, an error enum, or a `Result`-style type.
- The caller **MUST NOT** depend on an error-text output parameter to determine what happened.
- Error diagnostics **MUST NOT** be emitted via `std::cerr`, `printf`, `fprintf`, or similar direct console output. Use the project logger.
- Logging **MUST** include enough context to diagnose the failure, such as module name, operation name, and relevant identifiers. Logging **MUST NOT** expose secrets or sensitive user data.

### 5.2 Forbidden Examples

```cpp
// FORBIDDEN: error text is returned through an output parameter.
bool Initialize(const Config& config, String& outErrorText);

// FORBIDDEN: error text is returned through an output parameter.
bool ReadEntry(const Vsfo::IndexEntry& indexEntry, Entry& outEntry, String& outErrorText);
```

### 5.3 Required Examples

```cpp
// REQUIRED: status is returned; error details are logged inside the function.
bool Initialize(const Config& config);

// REQUIRED: status is returned; error details are logged inside the function.
bool ReadEntry(const Vsfo::IndexEntry& indexEntry, Entry& outEntry);
```

```cpp
bool Reader::ReadEntry(const Vsfo::IndexEntry& indexEntry, Entry& outEntry)
{
    if (!indexEntry.IsValid())
    {
        LOG_ERROR(
            "Reader",
            "ReadEntry failed: invalid index entry. id={}",
            indexEntry.Id);
        return false;
    }

    if (!LoadEntryPayload(indexEntry, outEntry))
    {
        LOG_ERROR(
            "Reader",
            "ReadEntry failed: could not load payload. id={}",
            indexEntry.Id);
        return false;
    }

    return true;
}
```
