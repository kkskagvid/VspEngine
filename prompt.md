## 任务
- 在 VspEngine/Assets/
    - **删除**现有所有文件
    - **创建 uassets 资源文件**，格式: 文件格式版本（major.minor）、文件大小、文件数据类型、数据
- 在 VspEditor/Assets/AssetsImporter.cs
    - 实现**资源导入器**: 读取资源文件，若读取图片资源则回去图片颜色数据，并转换为原始颜色数据（无压缩），保存为 uassets 资源文件；

## 测试
- 在 Engine/Source/Runtime/Tests 目录下创建和实现测试代码，不得在 Engine/Source/Runtime/Tests 目录以外的目录创建和实现测试代码
- 所有测试文件和类以 <测试项目> + Test 命名

## 归档
- 当所有任务完成时，请编写交接文档，即归档文件（Archive.md）。归档文件是 Read-Only，只允许追加内容，格式：日期，概述，改动，为何改动，交接内容