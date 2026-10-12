# AGENTS.md

## Overview
- 本项目为**托管对象模型**，由一个原生 C++20 应用程序承载，该应用程序通过 CoreCLR Hosting API（nethost + hostfxr）嵌入 .NET CoreCLR 10 运行时。

## Structure
```
|-- Runtime             Vsp 引擎运行时程序文件夹
|   |-- Editor          Vsp 引擎编辑器
|   |-- Launch          
|   |-- Tests
|   |-- VspCore         Vsp 引擎 cpp 核心层
|   |-- VspEngine       Vsp 引擎 C# 托管层
```

## Coding Preferences
- 修改代码前先阅读同模块已有实现，优先遵循仓库现有模式。

## Coding Style
- Function names use PascalCase.
- Fields inside classes and inside class functions use Hungarian notation.

