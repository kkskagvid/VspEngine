## Task
## All teams must complete the following tasks:
- Write a handover document when your team work done.

### Development Team
- 1. Use C# refactor VspBuildTool，and following the checklist to implement functions below：
    - Code compilation: 
    - Sources importer: When a source was puted in `Assets` director; The system will auto processing and generation engine interal format `.meta` to save importer settings and GUIDs
    - Build and Packing
- 2. C++ / C# Decoupling
    - The C++ side remains the engine core. The C# managed layer (formerly the scripting layer) is no longer directly coupled to the C++ side, and the C++ side no longer takes a direct dependency on the C# side; the two shall interact only through an intermediate layer. Concurrently, the term "scripting layer" is renamed to script backend.
