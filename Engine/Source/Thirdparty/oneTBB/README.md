# oneTBB 2023.2.0 — tbbmalloc runtime

Vendored from the Intel oneTBB 2023.2.0 offline installer
(`intel-onetbb-2023.2.0.494_offline.exe`) as the backing memory source for the
default `Vsp::IMemoryBackend` implementation used by `Vsp::Allocator`.

- `include/oneapi`, `include/tbb` — oneTBB headers as shipped.
- `Engine/Binaries/oneTBB/` — `tbbmalloc.lib`, `tbbmalloc_debug.lib` import
  libraries and the matching `tbbmalloc.dll` / `tbbmalloc_debug.dll`
  (vc14_uwd, dynamic CRT) for the Debug and Release configurations.

`Engine/Source/Runtime/Core/Src/Memory/TbbMallocMemoryBackend.cpp` is the only
engine translation unit that includes `<oneapi/tbb/scalable_allocator.h>` and
calls `scalable_aligned_malloc` / `scalable_aligned_free`. It implements the
`Vsp::IMemoryBackend` abstraction (`Core/Memory/MemoryBackend.h`) as the
built-in default backend (`TbbMalloc`). The allocator front-end
(`Templates/Allocator.cpp` / `Allocator.h`) only calls the abstract
`Allocate` / `Free`; no public header exposes oneTBB or its API.

The backend is replaceable without touching the allocator front-end:
`PortableMemoryBackend.cpp` is the `std::malloc`/`free` fallback selected with
the MSBuild property `-p:VspMemoryBackend=Portable` (that build compiles the
portable backend and does not link or stage tbbmalloc), and a custom backend
can be installed at run time with `Vsp::SetMemoryBackend`. With the default
`VspMemoryBackend=TbbMalloc`, `MSBuild/VspEngine.props` links the tbbmalloc
import library and stages the matching DLL beside each image that links Core.

oneTBB is licensed under the Apache License 2.0 (the notice is in each
header). `LICENSE.txt` is the Intel oneAPI end-user license shipped with the
installer.
