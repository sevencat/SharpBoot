# SharpBoot

Spring Boot 风格的 .NET IoC 注解框架。目标是把 Spring 的那套注解语义完整带到 .NET：组件扫描、构造/属性/方法注入、配置与占位符、SpEL 表达式、条件装配、生命周期、AOP 切面，并且**容器后端可替换**。

首个后端是 Autofac，后续计划支持 DryIoc。

## 当前状态

骨架阶段：公共契约与解决方案结构已就位，功能实现正在按 [docs/decisions.md](docs/decisions.md) 推进。任务进度见 `bds list`。

## 交付形态

只暴露一组包，用户通常只装两个：

| 包 | 说明 |
|---|---|
| `Sevencat.SharpBoot` | 门面兼引擎：注解、容器无关 SPI、SpEL 表达式引擎、装配编排（**零 NuGet 依赖**） |
| `Sevencat.SharpBoot.Autofac` | Autofac 后端，`Autofac.dll` 以 ILRepack 内部化内嵌 |
| `Sevencat.SharpBoot.DryIoc` | DryIoc 后端，DryIoc 以**源码**内嵌（public 类型已为 internal），无需 ILRepack |
| `Sevencat.SharpBoot.Configuration.Microsoft` | 可选：把 `IConfiguration` 适配成 SharpBoot 的 `IConfigurationView` |
| `Sevencat.SharpBoot.Host` | 可选：`IServiceCollection` ↔ SharpBoot 桥接，接入 Generic Host / ASP.NET Core |

```bash
dotnet add package Sevencat.SharpBoot.Autofac     # 或 Sevencat.SharpBoot.DryIoc
dotnet add package Sevencat.SharpBoot.Configuration.Microsoft   # 需要读 appsettings.json 时
dotnet add package Sevencat.SharpBoot.Host        # 需要接入 Microsoft.Extensions.Hosting 时
```

写类库或插件时只引用 `Sevencat.SharpBoot`，不会带入任何容器实现或配置库。

## 关键设计决定

完整清单见 [docs/decisions.md](docs/decisions.md)，其中几条最容易被误判：

- **默认生命周期是 Singleton（eager）**，对齐 Spring，而不是 `Autofac.Annotation` 的 Transient 懒加载。
- **只支持接口代理**，基于 BCL 的 `DispatchProxy`，不引入 Castle。因此切面只能作用于有接口的服务。
- **表达式自研**，实现 `#{}` 与 `${}`；不依赖已停止维护的 `Spring.EL`。
- **目标框架 `net8.0` + `net10.0`**，共用代码锁 C# 12。
- **不支持循环依赖**，属性环与构造器环都直接报错，用 `[Lazy]` 或 `ObjectFactory<T>` 打破。
- **不支持 NativeAOT / 裁剪**：扫描与反射装配跟裁剪本质对立，需要 AOT 请用别的 DI 方案。
- **不依赖任何配置库**：公开 API 用 `IConfigurationView`，`Microsoft.Extensions.Configuration` 走可选适配包。
  `.env` 文件由门面自带的零依赖解析器处理（`DotEnvConfigurationView`），不需要安装适配包。
- **`[Value]` 不只支持标量**：整串单个 `${key}` 且目标类型无法由字符串构造时，按配置节绑定，
  因此实体、`IList<T>`/`IReadOnlyList<T>`、`IDictionary<string,V>`/`IReadOnlyDictionary<string,V>` 都能注入。

## 构建

```bash
dotnet tool restore        # 首次：还原 ilrepack（用于内嵌容器）
dotnet build SharpBoot.sln
dotnet test SharpBoot.sln
```

`SharpBoot.Autofac` 在每次构建结束后把 `Autofac.dll` 内嵌进自身并 `internalize`，
因此输出目录里只有一个 `SharpBoot.Autofac.dll`。跳过 `dotnet tool restore` 会在这里报错。

打包会额外验证产物里没有独立的容器程序集：

```bash
dotnet pack SharpBoot.sln -c Release -o artifacts
```

## 许可

MIT
