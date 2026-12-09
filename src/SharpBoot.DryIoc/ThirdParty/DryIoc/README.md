# DryIoc 第三方源码

本目录存放 [DryIoc](https://github.com/dadhi/DryIoc) 的源码，用于让 `SharpBoot.DryIoc`
在不引入独立程序集的前提下提供容器后端。

## 来源

- 上游项目：https://github.com/dadhi/DryIoc
- 来源包：NuGet `DryIoc.Internal` 6.0.1
- 该包本身就是「源码 + public 类型已改为 internal」的发行形式，因此无需 ILRepack
- 文件：`Container.cs`、`Expression.cs`、`FastExpressionCompiler.cs`、`ImTools.cs`、`Messages.cs`

## 许可证

MIT，版权归 Maksim Volkau 所有。完整文本见同目录 `LICENSE.txt`，
且每个源文件头部都保留了原始版权声明。

## 本地改动

只做了两处**非逻辑性**改动，目的是让第三方源码在我们的严格构建设置下能编译：

1. **补 `#nullable disable`**：本项目全局 `Nullable=enable`，而 `Container.cs` 与
   `Messages.cs` 原文没有该指令，会因 null 性分析产生大量警告。
   （`Expression.cs`、`FastExpressionCompiler.cs`、`ImTools.cs` 上游已有。）
2. **补 `#pragma warning disable`**：本项目 `TreatWarningsAsErrors=true`，
   上游代码存在未赋值字段（CS0649）等告警，会让构建失败。
   抑制列表只作用于各自文件内部，不影响 SharpBoot 自身代码。

`Container.cs` 的插入位置刻意放在 `#define` 块之后：
`#define` 只能出现在文件首个 token 之前，提前会触发 CS1032。

## 升级步骤

1. 从新的 `DryIoc.Internal` 包中取出 `contentFiles/cs/netstandard2.1/DryIoc/*.cs`；
2. 覆盖本目录同名文件；
3. 重新执行补丁（补 `#nullable disable` 与 `#pragma warning disable`）；
4. 跑 `dotnet build` 与全部后端一致性测试；
5. 检查公开 API 审批测试仍然通过（确认没有 DryIoc 类型泄漏）。
