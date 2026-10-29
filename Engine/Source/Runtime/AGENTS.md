# AGENTS.md

## Overview
- 本项目为**托管对象模型**，由一个原生 C++20 应用程序承载，该应用程序通过 CoreCLR Hosting API（nethost + hostfxr）嵌入 .NET CoreCLR 10 运行时。

## Structure
```
- Core            核心层：日志、数学、容器、平台 API、错误/退出、事件、Jobs、
                  Profiler、CPU 内存分配器、时间、Application 状态
- Platforms       平台 API 实现，启动时注册到 Core
- RHI             Device/Buffer/Texture/CommandList 接口、命令录制、Shader 绑定、GPU 分配器 API
- VulkanRHI       Vulkan RHI 实现（Vulkan/VMA 类型全部位于 Internal/）
- Resource        资源句柄/加载、Shader 容器、VFS/路径、本地化、序列化
- World           场景数据模型（Entity/Component/Transform/Camera/Light/Collider 等）
- Physics         物理实现（窄相、世界求解、软体、粒子）
- UI              原生 UI：文本、Retained Layout、DrawList、WidgetCommand
- Render          GraphicsSystem、MeshFilter/MeshRenderer 视图、UIRenderer
- Scripting/DotnetHost  托管运行时宿主（hostfxr、程序集加载、bridge 表）
- Scripting/Interop     C ABI 导出 + ScriptHost（场景与托管脚本的桥）
- EngineHost      EngineHost.dll：聚合层、生命周期、EngineHost_* C ABI
- Launch          Launch_Game.exe / Launch_Editor.exe 应用外壳
- Managed         C#：Engine.Managed / Engine.Managed.UI / Engine.Managed.Profiler / Editor / Tests
- Tests           托管测试程序集
```

详细设计见 `docs/Architecture.md`。

## Coding Preferences
- 修改代码前先阅读同模块已有实现，优先遵循仓库现有模式。

## Coding Style
- Function names use PascalCase.
- Fields inside classes and inside class functions use Hungarian notation.
