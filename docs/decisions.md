# SharpBoot 设计决策记录

本文件是任务的唯一决策来源（对应 `bds` 中 `sharpboot-272972.1`）。所有实现必须与此处一致；若要改变结论，先改本文件并说明理由与影响面。

状态：已定稿（2026-12-09）

---

## 1. 交付形态

对外五个包，用户的典型操作是「装两个」：门面 + 一个后端（或后端+宿主的合成包）。

| 场景 | 安装 |
|---|---|
| 控制台 / 类库 | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Autofac`（或 `.DryIoc`） |
| Web / Generic Host | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Autofac.Host`（或 `.DryIoc.Host`） |

| NuGet 包 ID | 程序集名 | 根命名空间 | 内容 |
|---|---|---|---|
| `Sevencat.SharpBoot` | `SharpBoot.dll` | `SharpBoot` | 门面兼引擎 + `Microsoft.Extensions.Configuration` 适配层 |
| `Sevencat.SharpBoot.Autofac` | `SharpBoot.Autofac.dll` | `SharpBoot.Autofac` | Autofac 后端，ILRepack 内嵌 `Autofac.dll` |
| `Sevencat.SharpBoot.DryIoc` | `SharpBoot.DryIoc.dll` | `SharpBoot.DryIoc` | DryIoc 后端，**源码引入**（无需 ILRepack） |
| `Sevencat.SharpBoot.Autofac.Host` | `SharpBoot.Autofac.Host.dll` | `SharpBoot.Autofac.Host` | Autofac 后端 + 宿主桥接，合成单 dll |
| `Sevencat.SharpBoot.DryIoc.Host` | `SharpBoot.DryIoc.Host.dll` | `SharpBoot.DryIoc.Host` | DryIoc 后端 + 宿主桥接，合成单 dll |

**为什么配置适配层与宿主桥接不单独发包**：曾经有过
`SharpBoot.Configuration.Microsoft` 与 `SharpBoot.Host` 两个独立包，但四个后端/宿主包
若各自内嵌它们的副本，同一类型会出现在多个程序集里，任何同时引用两个后端的项目都会
`CS0433`/`CS0121`。收敛方式是：

- 配置适配层从独立包**搬进门面** `SharpBoot.dll`（类型只有一份，四个包共享同一引用）。
- 宿主桥接保留项目 `src/SharpBoot.Host`（`IsPackable=false`），由两个 Host 合成包以
  **源码链接**（`Compile Include`）编入，而不是引用它的 dll。

因此**四个后端/宿主包互斥**：同一项目只能引用其中一个。需要对照测试两个后端时拆成两个项目。

代价与取舍：门面不再是「零 NuGet 依赖」，需要 `Microsoft.Extensions.Configuration.*`。
换来的是「类型唯一 + 每个包 bin 里只产生一个 dll」。类型唯一性优先于零依赖：
后者可以被用户通过不引用配置 API 规避，前者一旦破坏就是编译期硬错误。

规则：

1. **包 ID 带厂商前缀，程序集名不带。** `AssemblyName` 与 `RootNamespace` 一致，用户 `using SharpBoot.Attributes;` 看不到任何厂商名。
2. **依赖方向单向**：实现包引用门面包，门面包不知道任何容器厂商。
3. **内嵌的容器程序集必须 `internalize`**，因此同一进程里两个都内嵌 Autofac 的库不会互相冲突。
4. **公开 API 不允许出现容器类型**（`Autofac.*`、`DryIoc.*`）。这是内嵌能成立的前提，也是后端可替换的保证。用 API 审批测试守住。
5. 实现包对容器的 `PackageReference` 必须 `PrivateAssets="all"`，否则用户会同时装到真正的 `Autofac.dll`，与内嵌副本撞类型标识。副作用是运行时资产不再复制到输出目录——这正好是我们想要的，ILRepack 直接从 NuGet 缓存取原 DLL。
6. 保留 `-p:EmbedBackend=false` 构建开关，产出「普通依赖 Autofac」的非合并版本，供排障与需要与真实 Autofac 共存的用户使用。
7. **不合并 `Microsoft.Extensions.*`**：`IConfiguration`、`IServiceProvider` 是宿主与用户代码共用的公共契约，合并或 internalize 会造成类型标识冲突。它们一律作为普通 NuGet 依赖传递。

### 1.1 内嵌的三个技术要点

实现见 `src/SharpBoot.Autofac/SharpBoot.Autofac.csproj` 的 `MergeEmbeddedBackend`。

**一、不要用 ILRepack 的 MSBuild task，直接调 `dotnet ilrepack` 命令行。**
`ILRepack.Lib.MSBuild.Task` 会额外把项目引用的程序集纳入合并，实测把 `SharpBoot.dll`
一并吞了进来，导致 `SharpBoot.Abstractions` 出现第二份 internal 副本，
下游调用后端时以 `MissingMethodException` 炸掉且极难定位。命令行方式能精确控制输入。

**二、主输入必须是 csc 的中间输出 `@(IntermediateAssembly)`（在 obj），不是 `$(TargetPath)`（在 bin）。**
`$(TargetPath)` 上一次可能已是合并产物，再合并会把容器重复叠加，体积逐次膨胀。
另外 `IntermediateAssembly` 是 **Item**，写成 `$(IntermediateAssembly)` 会得到空串，
此时 ILRepack 会把容器当成主程序集，产出完全错误的产物。

**三、`LibraryPath` 只给被测容器的目录，不要包含输出目录。**
合并成功后的产物特征：体积约等于自身 + 容器，`Autofac.*` 类型全部为 `internal`，
且**不含任何 `SharpBoot.Abstractions` 类型**。第三条由 `ContractTests` 的
「后端程序集不包含 SharpBoot 命名空间的类型」守住。

内嵌工具通过仓库根的 `.config/dotnet-tools.json` 声明，构建前需要 `dotnet tool restore`。

### 1.2 DryIoc 用源码引入，不用 ILRepack

DryIoc 后端走的是**另一条路线**：上游本身提供 `DryIoc.Internal` 源码包
（「源码 + public 类型已改为 internal」），因此直接把源码编入 `SharpBoot.DryIoc.dll` 即可，
不需要 ILRepack，也不需要处理强名称：

| 项 | Autofac 后端 | DryIoc 后端 |
|---|---|---|
| 引入方式 | NuGet 编译产物 + ILRepack 合并 | 源码直接编入（vendored） |
| 类型 internal 化 | ILRepack `/internalize` | 上游包已完成 |
| 构建依赖 | `dotnet-ilrepack` 工具 | 无 |
| 强名称 | 需处理（Autofac 已签名） | 无（源码编译，未签名） |
| 升级成本 | 重新合并 + 验证 | 复制源码 + 重跑补丁 + 验证 |

源码位于 `src/SharpBoot.DryIoc/ThirdParty/DryIoc/`，每个文件头部保留原始 MIT 版权声明，
同目录另有 `README.md` 记录来源与升级步骤。

**本地只做三处非逻辑改动**：

1. 补 `#nullable disable`（`Container.cs`、`Messages.cs` 原缺）。
2. 补 `#pragma warning disable`（上游有未赋值字段等告警，而本项目 warnings-as-errors）。
3. `Opt<T>` 从 `public` 改为 `internal`——**这是上游 `DryIoc.Internal` 包的漏改**，
   若不处理它会出现在 `SharpBoot.DryIoc` 的公开 API 上，被 API 审批测试抓到。

第 3 条是「内嵌即承诺不暴露」这条约束的直接后果：只要有一个类型漏了，
整个「后端可替换、公开面干净」的设计就被破坏。

**命名空间遮蔽的坑**：我们的根命名空间是 `SharpBoot.DryIoc`，会遮蔽根级的 `DryIoc`。
因此凡是要用 DryIoc 类型的文件都必须显式写 `using DryIoc;`，
并且 `IContainer` 要 alias 到 `SharpBoot.Abstractions.IContainer` 以消除歧义。

**注册索引**：DryIoc 的 `IsRegistered` 挂在 `IRegistrator` 上（子作用域拿不到），
而用 `ResolveMany` 统计数量会**真的创建实例**、把单例提前实例化。
因此注册期单独建一份 `DryIocRegistryIndex`（服务键集合 + 名称索引 + 计数 + 集合键），
运行期只读。Autofac 后端「只查自有登记」的做法与此一致。

索引里的「集合键」专门解决集合语义差异：DryIoc 的 `IEnumerable<T>` 包装器会把带名称的注册
也收进结果，而 Autofac 只收无名注册。所以 DryIoc 后端为每个无名服务键额外登记一个内部集合键，
`ResolveAll` 按这些键逐项解析（同一个工厂对象复用单例缓存），并对未显式登记的 `T[]` 走同一路径。

**开放泛型的限制**：DryIoc 后端对开放泛型直接交给 DryIoc 自己构造（构造器注入可用），
属性注入与 AOP 不生效，并记 `SB1070` 诊断。原因是解析时才闭合，此时拿不到扫描期元数据。
Autofac 后端目前没有这条限制。

**开放泛型覆盖闭合形态**：一次 `IRepository<>` 注册必须让 `IRepository<Foo>` 可注入，
两个后端都要成立。Autofac 后端直接问 Autofac（`TryResolve(IEnumerable<T>)`），天然成立；
DryIoc 后端靠自建索引回答「有没有注册」，所以索引的 `Count` / `Contains` 都要回落开放泛型定义
（`CollectionKeys` 早就这么做了，`Count` / `Contains` 曾经漏掉）。
漏掉的后果不是「容器解析失败」，而是**容器根本没被问到**：
`DefaultBeanActivator` 先看候选数量，为 0 就直接判未注册并抛 `InjectionException`，
于是宿主注册的 `ILogger<T>` / `IOptions<T>` 这类开放泛型服务注入不进 `[Component]`/`[Service]` 组件。
回归测试见 `tests/SharpBoot.Tests/OpenGenericTests.cs`（双后端）。

`SharpBoot.dll` 内部组织结构（单程序集，四个命名空间）：

```
SharpBoot.Attributes      注解全集
SharpBoot.Abstractions    IContainer / IServiceScope / IContainerBackend / IActivationContext
                          IBeanFactory / IExpressionEngine / IPropertyResolver / IProxyFactory
                          IocModule / IIocModule / BeanDefinition / ServiceKey / 诊断接口
SharpBoot.Expressions     SpEL 引擎（自研，零第三方依赖）
SharpBoot.Engine          扫描、条件、注入、生命周期、AOP 链编排
```

编排逻辑（扫描/注入/AOP）放在门面里，因为它只通过 `IContainerBackend` 与容器交互。换后端只需要写一个后端项目，不复制引擎。

### 1.3 宿主桥接（`Sevencat.SharpBoot.Host`，不单独发布）

`IServiceCollection` ↔ SharpBoot 的第二条入口，供 Generic Host 与 ASP.NET Core 使用。

**为什么不发布独立包**：宿主桥接原本也是独立包，但四个后端/宿主包都要内嵌它，
同一类型会出现在多个程序集里（`CS0433`）。现在的做法是保留项目
`src/SharpBoot.Host`（`IsPackable=false`）作为源码边界，由
`SharpBoot.Autofac.Host` / `SharpBoot.DryIoc.Host` 用 `Compile Include` 链接源码编入。

**为什么宿主桥接放不进另一端（门面）**：门面已经因配置适配层依赖
`Microsoft.Extensions.Configuration.*`；再放进 `DependencyInjection.Abstractions` 会让
「纯类库使用者」也被拖入 DI 生态。宿主桥接只对真正用 Generic Host 的人有价值，
所以它跟着 Host 合成包走。

**不依赖任何厂商集成包**：`Autofac.Extensions.DependencyInjection` 按强名称绑定真实 Autofac，
而我们的 Autofac 被 ILRepack 内部化，两者类型标识不同，不能混用。
因此自写 `IServiceProviderFactory<SharpBootContainerBuilder>`，泛型参数是自家类型。

**与 `AutofacServiceProviderFactory` 的关系**：是<b>替代关系</b>，不是共存关系。
Web/控制台接入只需把

```csharp
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
```

换成

```csharp
builder.Host.UseServiceProviderFactory(
    new SharpBootContainerBuilder()
        .UseBackend(activator => new AutofacContainerBackend(activator)));
```

`SharpBootContainerBuilder` 自身就是工厂：宿主会先调 `CreateBuilder(services)` 再调
`CreateServiceProvider(...)`，两次调用共享同一份配置（后端、扫描范围、模块），
因此写在实例上的设置不会丢。

**映射规则**：

| `ServiceDescriptor` | SharpBoot |
|---|---|
| `Singleton` / `Scoped` / `Transient` | `Singleton` / `Scoped` / `Prototype` |
| `ImplementationInstance` | 工厂直接返回该实例 |
| `ImplementationFactory` | 工厂调用用户委托，参数是当前作用域的 `IServiceProvider` |
| `ImplementationType` | 工厂调用 **`ActivatorUtilities.CreateInstance`**；`Descriptor` 为 null |

**为什么 `ImplementationType` 交给 `ActivatorUtilities` 而不是自家激活器**：
框架服务普遍有多个构造器重载与可选依赖，`ActivatorUtilities` 的「选可解析参数最多的构造器、
可选参数留空」是它们的既定前提。自研复刻既脆弱又容易踩空——实测把
`LoggerFactory`、`OptionsFactory<>` 交给反射构造会因为在特定参数上注入 `null` 而在框架内部抛
`NullReferenceException`，或在 DryIoc 注册开放泛型时直接抛
`UnableToSelectSinglePublicConstructorFromMultiple`。

**与扫描注册的关键差异**（写进文档而不是猜）：

- `ImplementationType` 映射的注册**没有扫描期元数据**，因此属性/字段注入、`[PostConstruct]`、
  `[Autowired]` 方法、AOP 织入都不生效，只有构造器注入可用。需要这些能力请改用 `[Component]` 扫描。
- 映射出的注册不在 `scanResult.Components` 里，因此**不参与 eager 预实例化**——
  这正好符合 MS.DI「单例首次解析才创建」的语义，不需要额外开关。
- `AddSingleton(instance)` 传入的实例由容器托管释放（Autofac 会释放工厂返回的可释放对象），
  与 MS.DI「不释放外部实例」不同。

**非宿主的导入入口**：`SharpBootBuilder.ImportServiceCollection(services)`（同一套映射规则，
以 `IocModule` 形式登记在「阶段一 A」，因此后续组件的条件装配能看到它们）。
它适合控制台/库/测试；纯 MS.DI 项目没有任何注解组件，因此该扩展会自动放开「必须指定扫描范围」的检查。

**解析语义对齐 MS.DI**：

- 未注册返回 `null`；`GetRequiredService` 抛 `InvalidOperationException`。
- `IEnumerable<T>` 在零注册时返回**空集合**，不是 `null`。
- 同类型多注册时 `GetService<T>()` 返回**最后一个**。实现方式是给最后一条注册额外挂一个内部名称键
  （`\u0001sdi-last:<类型全名>`），因此同一条注册不会产生两个实例，也不影响集合解析。
- 带键注册（`AddKeyedSingleton`）要求键是字符串，映射成名称键；非字符串键在构建期直接报错。
- 带键注册的实现类型若把键声明成 `[ServiceKey]` 参数（`AddOpenApi()` 的 `OpenApiDocumentService(string documentName)`
  就是这种形态），桥接层会把服务键作为实参交给 `ActivatorUtilities`；没有该参数时照常构造，
  不再退化成「引擎反射激活 + 猜依赖」。
- 实现 `IServiceProviderIsService`、`ISupportRequiredService`、`IKeyedServiceProvider`，
  避免框架侧拿到「只能做 Base 解析」的残缺提供者。

## 2. 模块扩展点

```csharp
public interface IIocModule
{
    // 最小识别面：容器与宿主据此发现模块
}

public abstract class IocModule : IIocModule
{
    // 可覆写的注册钩子，由引擎在注册阶段调用
}
```

- 名字叫 `IocModule`，不叫 `Module`（避免与 `Autofac.Module` 同名歧义），也不叫 `ApplicationModule`（`Application` 含义过窄）。
- 与 `Autofac.Module` 无任何继承关系；内嵌后 `Autofac.Module` 已不可见，双重保险。
- `IIocModule` 只暴露最小成员，供「只引用门面包」的类库做标记；`IocModule` 提供可覆写钩子。

## 3. 目标框架

```xml
<TargetFrameworks>net8.0;net10.0</TargetFrameworks>
<LangVersion>12</LangVersion>
```

- **最低 `net8.0`**。`DispatchProxy`、`RuntimeFeature.IsDynamicCodeSupported`、`IsAotCompatible`、`EnableConfigurationBindingGenerator`、`RequiresDynamicCode` 在 net8 全部齐备。
- 不支持 net6/net7（已 EOL，且配置源生成器与 AOT 分析器缺失）。
- 库多目标，**测试与示例只跑 `net10.0`**，CI 不需要装多套测试宿主。
- 共用代码锁 **C# 12**。C# 13/14 语法（`field`、`params ReadOnlySpan`、扩展成员）一律不用，不开 `#if` 分裂代码。
- net8 已于 2026-11-10 结束支持，仅作兼容性目标，不承诺安全补丁。

工程属性（所有项目统一）：

```
Nullable=enable
TreatWarningsAsErrors=true
GenerateDocumentationFile=true      // 缺失 XML 注释即 error（CS1591）
IsAotCompatible=true
IsTrimmable=true
EnableConfigurationBindingGenerator=true
```

## 4. 注解面

命名对齐 Spring，不沿用 `Autofac.Annotation` 的拼写错误（`PreDestory`）。

### 4.1 组件声明

| 注解 | 目标 | 语义 |
|---|---|---|
| `[Component]` | Class | 通用组件；`Name`、`Lifetime` 可设 |
| `[Service]` | Class | `Component` 的语义别名，用于服务层 |
| `[Repository]` | Class | 同上，用于持久层 |
| `[Controller]` / `[RestController]` | Class | 同上，标记 Web 层 |
| `[Configuration]` | Class | 配置类，内部 `[Bean]` 方法产出定义 |
| `[ConfigurationProperties(prefix)]` | Class | 前缀绑定强类型配置，注册为单例 |

派生注解不引入新的运行时语义，只是可读性标记；引擎按「是否继承自 `ComponentAttribute`」统一识别，避免开关式枚举。

### 4.2 注册与导入

| 注解 | 目标 | 语义 |
|---|---|---|
| `[Bean]` | Method | 方法返回值注册为 Bean；支持 `Name`、`Lifetime`、`InitMethod`、`DestroyMethod`、`DependsOn` |
| `[Import(params Type[])]` | Class | 导入组件、`IImportSelector` 或 `IImportBeanDefinitionRegistrar` 实现 |
| `IImportSelector`（接口） | — | `SelectImports(...)` 返回要导入的类型 |
| `IImportBeanDefinitionRegistrar`（接口） | — | `RegisterBeanDefinitions(...)` 拿到注册上下文做任意登记 |
| `[ComponentScan(...)]` | Class | 声明扫描范围（程序集 + 命名空间前缀） |
| `IocModule` / `IIocModule` | — | 代码式注册入口 |
| `[AliasFor(attr, Annotation = ...)]` | Property / Field | 组合注解的属性别名，把自定义注解的值映射到元注解 |

### 4.2.1 自动配置

自动配置是**独立的一套机制**，不是「带条件的普通配置类」。三处语义不同：

| 注解 | 目标 | 语义 |
|---|---|---|
| `[AutoConfiguration]` | Class | 自动配置类，含 `Name`、`Before`、`After`、`Scannable` |
| `[AutoConfigureBefore(types)]` | Class | 本配置必须在这些类之前注册；也可用 `Names` 按类名声明 |
| `[AutoConfigureAfter(types)]` | Class | 本配置必须在这些类之后注册 |
| `[AutoConfigureOrder(int)]` | Class | 自动配置整体的排序权重，优先于 `before`/`after` |

三个约定：

1. **只能经清单注册，不参与组件扫描。** 清单是程序集内嵌资源 `SharpBoot.imports`，每行一个类型全名，`#` 开头为注释。被扫描到时跳过并记 `SB1052`。理由：自动配置条件通常很宽（「没有就补一个」），被误扫会与用户注册产生顺序竞争。
2. **两阶段注册。** `ScanResult.Components`（用户侧）先注册；`ScanResult.AutoConfigurations` 在用户侧全部完成后再处理。这是 `[ConditionalOnMissingBean]` 能实现「默认实现 + 用户覆盖」的前提。
3. **排除走配置而非注解。** `ScanOptions.ExcludedAutoConfigurations` / `ExcludedAutoConfigurationNames` 对应 `spring.autoconfigure.exclude`。排序出现环时报 `SB1051` 并退化为稳定顺序，不阻止启动。

### 4.3 注入

| 注解 | 目标 | 语义 |
|---|---|---|
| `[Autowired(required)]` | Constructor / Property / Field / Method | 按类型注入（Spring 风格） |
| `[Inject(required)]` | 同上 | JSR-330，语义等价于 `[Autowired]` |
| `[Resource(name)]` | Property / Field / Parameter / Method | JSR-250，默认按名称注入；未给名时取成员名 |
| `[Qualifier(name)]` | 参数 / 属性 / 字段 | 按名称限定，可与三种注入注解组合 |
| `[Named(value)]` | 参数 / 属性 / 字段 / 类 | JSR-330 名称限定，等价于 `[Qualifier]` |
| `[Value(text)]` | 参数 / 属性 / 字段 | 配置值注入，支持 `${}` 与 `#{}`，见 §6 |
| `[Primary]` | Class / Method | 同类型多候选时的首选 |
| `[Lazy]` | Class / 参数 / 属性 / 字段 | 延迟创建；类级另表示不参与 eager 预实例化 |

三种注入注解语义等价，可混用；名称限定的优先级为「注入注解自带名称 > `[Qualifier]` > `[Named]`」。

### 4.4 生命周期与顺序

| 注解 | 目标 | 语义 |
|---|---|---|
| `[Scope(lifetime)]` | Class / Method | `Singleton` / `Prototype` / `Scoped` |
| `[PostConstruct]` | Method | 依赖注入完成后调用 |
| `[PreDestroy]` | Method | 容器释放前调用（注意拼写是 `PreDestroy`） |
| `[DependsOn(params ...)]` | Class / Method | 强制先实例化的类型或 Bean 名；缺失不致命 |
| `[Order(index)]` | Class / Method | 注册与通知链顺序，值小者优先/在外层 |
| `[Profile(...)]` | Class / Method | 仅在指定 profile 激活时注册 |

### 4.5 配置

| 注解 | 目标 | 语义 |
|---|---|---|
| `[PropertySource(path)]` | Class | 附加配置源；`Path`、`Order`、`Optional`、`ReloadOnChange` |
| `[ConfigurationProperties(prefix)]` | Class | 按前缀绑定到强类型对象 |
| `[EnableConfigurationProperties(types)]` | Class | 显式列出要绑定的配置类型，不依赖扫描 |
| `[ConfigurationPropertiesScan(packages)]` | Class | 按命名空间扫描配置类型；AOT 下应改用上一条 |
| `[ConstructorBinding]` | Class / Constructor | 配置类型走构造器绑定而非属性赋值 |
| `[Profile]` | Class | 见上 |

### 4.6 条件装配

| 注解 | 语义 |
|---|---|
| `[ConditionalOnBean]` / `[ConditionalOnMissingBean]` | 容器中是否已存在（可指定类型与名称） |
| `[ConditionalOnSingleCandidate(type)]` | 指定类型恰好一个候选时成立 |
| `[ConditionalOnClass]` / `[ConditionalOnMissingClass]` | 指定类型是否可加载 |
| `[ConditionalOnProperty]` | 配置项是否存在/等于指定值/不等于指定值 |
| `[ConditionalOnExpression]` | 表达式为真 |
| `[Conditional]`（抽象基类） | 自定义条件扩展点，实现 `Matches(IConditionContext)` |

Web 相关条件（`OnWebApplication`、`OnWarDeployment`、`OnResource`、`OnJava`）**暂不实现**，
等 `SharpBoot.Web` 存在后再补，否则只能写无法验证的判定逻辑。

### 4.8 条件求值时机

条件**不是**统一时机求值，分三类：

| 场景 | 时机 | 原因 |
|---|---|---|
| 用户侧组件与 `[Bean]` 方法 | 注册阶段按顺序即时求值 | `OnBean` 只看到此前注册，符合 Spring |
| `[AutoConfiguration]` 类级条件 | 用户侧全部完成之后 | 保证自动配置能看到用户的全部定义 |
| `[AutoConfiguration]` 内 `[Bean]` 条件 | 同上，逐条按声明顺序 | `OnMissingBean` 实现「默认实现 + 用户覆盖」 |

因此 `[ConditionalOnMissingBean]` 用在普通 `[Bean]` 方法上有顺序陷阱：若目标 Bean 在之后才注册，判断会误判。用在自动配置里则由两阶段保证正确。

### 4.8.1 启动编排顺序

`SharpBootEngine.Start` 的固定顺序：

```
1. 扫描（ComponentScanner.Scan）          产出用户组件 + 已排序的自动配置清单
2. 执行模块（IocModule.Configure）        可提前登记，让后续用户组件的条件看到它们
3. 阶段一：用户侧组件逐条求值条件并注册    条件只看到此前注册
4. 执行导入注册器（IImportBeanDefinitionRegistrar）
5. 阶段二：自动配置逐条求值条件并注册      能看到阶段一全部
6. 登记现成实例（AddInstance）             最后登记，可覆盖同名组件
7. 后端 Build()
```

模块排在最前、现成实例排在最后，都是刻意的：模块通常登记基础设施（让业务组件能依赖），现成实例用于测试替身（应当能覆盖真实实现）。

无元数据的注册（模块手工 `context.Add(...)`）由激活器退化为「按构造器创建 + 构造参数按类型解析」，不做成员注入与生命周期回调——这让 `IocModule` 能登记不参与注解体系的第三方类型。

### 4.8.2 单个组件的激活顺序（原子性）

**关键点：单组件的整套流程是原子的**，不是「先全部构造、再全部初始化」。
每个组件完整走完下面七步，才轮到下一个组件（由规格测试 `DiFlowTests` 固化，双后端一致）：

```
1. 构造（先递归解析依赖——依赖会完整走完这套流程后才返回）
2. 属性 / 字段 / [Autowired] 方法注入
3. 所有 IBeanPostProcessor.BeforeInitialization（按 [Order] 升序）
4. [PostConstruct]
5. InitMethod
6. 所有 IBeanPostProcessor.AfterInitialization（按 [Order] 升序）
7. 就绪，返回给容器（此时才织入 AOP 代理）
```

实测序列（`Earliest` 的 Order 最小，后置处理器 A/B 的 Order 分别为 1/2）：

```
Earliest.ctor
A.Before(Earliest) → B.Before(Earliest)     ← 全部 Before 按 Order 升序
Earliest.PostConstruct                      ← 在全部 Before 之后、全部 After 之前
A.After(Earliest) → B.After(Earliest)       ← 全部 After 按 Order 升序
First.ctor                                  ← 上一个组件完全结束后才开始
...
StartA.Start → StartB.Start                 ← 启动钩子在全部预实例化之后
```

**推论一：依赖先完成全流程。** `Second` 依赖 `First` 时，`First.PostConstruct` 早于 `Second.ctor`，
即构造器里拿到的依赖已经处于完全可用状态。

**推论二：`[Order]` 只决定组件之间的尝试顺序，依赖会插队。** 被依赖者永远先创建，
即使它的 `[Order]` 更大（见 §5.1）。

**推论三：后置处理器按 `[Order]` 升序串联，且每个组件都会经过全部处理器**
（处理器自己除外，避免递归）。返回值替换会传递给后续处理器。

### 4.8.3 销毁顺序

```
app.Dispose()
  → 单例按「创建顺序的逆序」逐个执行 [PreDestroy] → DestroyMethod
  → 容器 Dispose（释放 IDisposable 实例）
```

单个销毁回调失败只记 `SB1017`，不中断其它资源释放；重复 `Dispose()` 只执行一次。

**三种生命周期的销毁归属**（双后端实测一致）：

| 生命周期 | 触发点 | 注解回调 | `IDisposable` |
|---|---|---|---|
| `Singleton` | `app.Dispose()` | 引擎 `Shutdown` 逆序执行 | 容器释放（在回调之后） |
| `Scoped` | `scope.Dispose()` | 后端在作用域释放时回调 `IBeanReleaser` | 容器释放（在回调之后） |
| `Prototype` | 不触发 | 不执行 | 不释放（与 Spring 一致） |

**为什么 Scoped 要经 `IBeanReleaser`**：实例的存活期由作用域决定，只有后端知道「某个作用域正在释放」。
因此新增可选接口 `IBeanReleaser`（而不是给 `IBeanActivator` 加方法，避免破坏第三方实现），
后端检测到激活器实现了它才回调。

两个后端把「作用域释放」统一收成一个轻量释放句柄（Autofac 的 `AutofacReleaseHandle`、
DryIoc 的 `ScopedReleaseHandle`），句柄内部固定做两件事：

1. 执行注解回调（`[PreDestroy]` → `DestroyMethod`）；
2. `IDisposable.Dispose()`。

挂载点各用所在容器的原生能力：Autofac 用 `ILifetimeScope.Disposer.AddInstanceForDisposal`，
DryIoc 用 `IScope.TrackDisposable` 并给出**递减的 disposalOrder**（保证回调先于 `Dispose`）。
两边的容器都把句柄按「后创建先释放」的顺序弹出，因此顺序不需要额外编排。

**根容器也是一个作用域**，这条设计让上面这套机制不必区分根与子作用域：根作用域同样有
`Disposer` / `IScope`，从根解析的 Scoped 实例就挂在根上，随容器释放。
早期版本为了「根上解析 Scoped 必须报错」额外维护了类型集合、四路径拦截与固定作用域 tag，
现在这些全部删除。

**Autofac 的 `Ownership = ExternallyOwned` 坑**：本项目用
`RegistrationBuilder.ForDelegate` 注册工厂委托，该 API 产生的注册**不保证**由 Autofac 释放实例
（实测 Scoped 组件会被判定为 `ExternallyOwned`，作用域释放时不会 dispose）。
两个后端因此都显式声明「外部所有」（DryIoc 侧是 `Reuse.Transient`），释放只由上面的句柄负责，
避免「容器 dispose 一次 + 句柄 dispose 一次」的双重释放。
顺带说明：`builder.Register(lambda)` 的泛型参数会由 lambda 返回类型推导为 `object`，
同样导致 Autofac 按 `object` 判断可释放性而漏掉释放，这也是改用 `ForDelegate` 并显式给出实现类型的原因。


### 4.7 AOP

| 注解 | 目标 | 语义 |
|---|---|---|
| `[Aspect]` | Class | 切面类，本身是 Bean |
| `[Pointcut(expr)]` | Method | AspectJ 子集表达式，见 §8 |
| `[Before]` / `[Around]` / `[After]` / `[AfterReturning]` / `[AfterThrowing]` | Method | 通知方法 |
| `[IgnoreAop]` | Class / Method | 排除切面，保留以兼容原库用法 |

### 4.9 装配日志与报告

两套互补设施，都在 `ScanOptions` 上开启：

| 设施 | 开关 | 用途 |
|---|---|---|
| `ISharpBootLogger` | `ScanOptions.Logger` | 流式日志，不保留历史，无额外内存开销 |
| `RegistrationReport` | `ScanOptions.CollectReport = true` | 完整决策快照，可 `ToText()` 输出 |

日志级别分工：

- `Information`：扫描开始参数、扫描完成摘要（程序集/组件/自动配置/跳过数量与耗时）。
- `Debug`：每个程序集的类型与组件计数、每个组件的注册顺序与服务键与生命周期与注入点数量、每个被跳过类型的原因、自动配置排序结果。
- `Trace`：每个注入点的目标与方式（按类型/按名/配置文本/可选）、`[Autowired]` 方法、生命周期回调、`@Bean` 产出细节。

`ISharpBootLogger` 只定义 `IsEnabled` + `Log` 两个成员，接入 `Microsoft.Extensions.Logging` 只需三行适配器。**调用方必须先查 `IsEnabled` 再拼接消息**——扫描期遍历大量类型，无条件拼接会让「关掉日志」变成纯浪费。

接入示例（放在使用方，不需要额外依赖）：

```csharp
sealed class MsLogger(ILogger logger) : ISharpBootLogger
{
    public bool IsEnabled(SharpBootLogLevel level) => logger.IsEnabled(Map(level));

    public void Log(SharpBootLogLevel level, string message, Exception? error = null)
        => logger.Log(Map(level), error, "{Message}", message);

    static LogLevel Map(SharpBootLogLevel level) => level switch
    {
        SharpBootLogLevel.Trace => LogLevel.Trace,
        SharpBootLogLevel.Debug => LogLevel.Debug,
        SharpBootLogLevel.Information => LogLevel.Information,
        SharpBootLogLevel.Warning => LogLevel.Warning,
        _ => LogLevel.Error,
    };
}
```

报告与诊断的分工：`SharpBootDiagnostic` 只记「有问题的」事件；`RegistrationReport` 记录「全部决策」，包括正常注册项与被跳过项及原因。报告默认关闭，因为它要为每条决策保留类型引用与文本。

## 5. 解析与生命周期语义
### 5.1 默认生命周期是 Singleton

这是与 `Autofac.Annotation` 最重要的差异——它默认 transient，我们默认 singleton（对齐 Spring）。全局默认可用配置改写，单点用 `[Scope]` 覆盖。

- **Singleton 默认 eager**：容器构建完成后立即实例化，实例化顺序按 `[Order]` + `MetadataToken`（同 Spring 的依赖排序思路）。
- `[Lazy]` 的 singleton 不参与 eager。
- **Prototype** 每次解析新实例，销毁由容器托管。
- **Scoped** 每个作用域一个实例。

### 5.2 构造器选择

1. 标了 `[Autowired]` 的构造器优先；有多个则报错。
2. 无标注时选「可解析参数最多」的公开构造器；平手时取参数最多者；仍平手报错并列出候选。

### 5.3 循环依赖

**不支持任何形式的循环依赖**，包括构造器环与属性/字段环。

- 检测到环时抛 `CircularDependencyException`，消息包含完整链路。
- **`[Lazy]` / `ObjectFactory<T>` 不能打破构造器环**：容器在激活前就做环检测，
  延迟包装在这个阶段还不存在。它们只能推迟「首次解析」的时机，适用于「顺序依赖」而非「循环依赖」。
- 正确做法是重构依赖方向（提取第三方类型）、改为依赖 `IContainer` 按需解析，
  或把双向关系拆成事件/回调。

理由：属性环需要「提前暴露未完成注入的实例」。这个能力在 Spring 里由三级缓存实现，而我们的后端是 Autofac——它的解析管道在激活前就做循环检测，早于引擎的注入流程，无法插入半成品。要支持只能绕过容器管道自己造一套实例管理，等于重造容器，与「门面只做编排」的架构冲突。

明确报错比隐式半成品更安全：半成品实例在被注入完成前被别的对象使用，是难以排查的时序问题。

### 5.4 初始化与销毁顺序

```
构造 → 属性/字段注入 → [Autowired] 方法 → BeanPostProcessor.Before
→ [PostConstruct] → InitMethod → BeanPostProcessor.After → 就绪
→ （释放时）[PreDestroy] → DestroyMethod → Dispose
```

支持 `IAsyncDisposable`，异步路径优先。

补充约定：

- 生命周期方法必须无参；允许返回 `void`/`Task`/`ValueTask`，引擎同步等待。
- 销毁回调**逆序**执行（后创建的先销毁），且单个回调失败只记诊断、不中断其它资源释放。
- 重复 `Dispose()` 只执行一次销毁。
- `[DependsOn]` 缺失只记诊断，不阻止启动。
- **单例默认 eager**：容器构建完成后立即实例化所有非 `[Lazy]` 单例，让配置错误在启动期暴露。
  单个失败记 `SB1019` 并继续，避免一个 Bean 坏掉就看不到其它诊断。
- `IBeanPostProcessor` 与 `IOrderedStartable` 本身也是 Bean，但后置处理器**不会处理自己**（避免递归）。
- 启动钩子按 `Index` 升序、再按类型全名排序执行，且在预实例化之后。

### 5.5 集合注入与名称映射

两种互补形态，对应 Spring 的 `List<T>` 与 `Map<String, T>`：

| 声明 | 收哪些注册 | 结果 |
|---|---|---|
| `IEnumerable<T>` | 全部**无名**注册 | 元素数组（顺序 = 注册顺序） |
| `IReadOnlyDictionary<string, T>` / `IDictionary<string, T>` / `Dictionary<string, T>` | 全部**具名**注册 | `Dictionary<string, T>`（键 = Bean 名） |

**集合（`IEnumerable<T>`）**：

- 唯一支持面是 `IEnumerable<T>`：按元素类型收集全部**无名**注册，顺序与注册顺序一致。
- **无名**指没有名称键的注册。`[Service("alpha")]` 这类注册同时挂无名键与名称键，
  进入集合的只有无名那一份，按名解析不受影响。
- `List<T>`、`IList<T>`、`IReadOnlyList<T>` 不作为支持面：两个后端行为不一致
  （Autofac 凭集合适配器偶然可用，DryIoc 会把命名注册算进去而出现重复项），
  需要集合时请声明 `IEnumerable<T>`。
- `T[]` 在解析层按 `IEnumerable<T>` 同样处理（仅当 `T[]` 本身未被显式登记为服务时）；
  但它是实现细节，不建议依赖。
- 后端差异由后端自己抹平：Autofac 的 `IEnumerable<T>` 天然只收无名注册；
  DryIoc 后端为每个无名服务键额外登记内部集合键，`ResolveAll` 按这些键逐项解析，
  并把未显式登记的 `T[]` 也导入同一路径（详见 §1.2「注册索引」）。

**名称映射（字典）**：

- 容器契约是 `IContainer.ResolveAllNamed(Type)`，两个后端各自实现：
  Autofac 用注册期收集的服务键筛选（避开 `ComponentRegistry` 里的框架内部注册），
  DryIoc 用注册索引里的「类型 → 名称列表」。
- **只收具名键**：无名键（按类型解析用）与 `[Primary]` 专用键都不进结果，
  否则同一实现会出现两次、键还是推导出来的类名。
- 键是 Bean 名：`[Service("alipay")]` → `alipay`；未显式命名时用引擎推导名（类型名首字母小写）。
- 注入路径与集合一样补织入：字典里的值是**代理**而非裸实例，且按目标实例记忆化，
  因此「集合里的那份」与「映射里的那份」是同一个对象。
- 为什么不做成「注册一个字典服务」：字典的键集合取决于注册表，而注册在容器构建前才确定；
  在激活期按需构造既避免了时序问题，也不需要在后端里表达「聚合键」。

### 5.6 容器自注入与根容器作用域

**`IContainer` / `IServiceScope` 可注入**，等价于 Autofac 的 `ILifetimeScope` 可注入、
Spring 的 `ApplicationContext` 可注入。

实现不走后端注册，而是在两处短路：

| 路径 | 处理者 |
|---|---|
| 注入（构造器/属性/方法） | `DefaultBeanActivator.ResolveByType` 直接返回 `context.Container` |
| 应用层 `Resolve`/`ResolveOptional` | `SelfResolvingContainerView`（引擎最外层装饰器，`CreateScope` 也包一层） |

不走注册的理由是硬的：**循环**——容器必须先于容器存在，把 `IContainer` 注册进后端
等于让后端构造自己。原先还有一条「后端注册成 `Scoped` 时根容器取不到」的理由，
已随下面的根作用域语义消失。

语义：注入到的是**当前作用域的视图**（Scoped 组件拿到自己所在作用域，Singleton 拿到根容器）。
`IServiceScope` 是**不拥有**作用域的包装——`Dispose` 它不会拆掉真实作用域，
否则一个 Bean 里的 `using` 就能把整个应用的作用域拆掉。

#### 根容器本身就是一个作用域

根容器被当作一个作用域参与 Scoped 缓存，而不是特判成 Singleton、也不是直接报错：

| 解析位置 | Scoped 结果 |
|---|---|
| 根容器（`app.Container.Resolve<T>()`） | 应用生命周期内唯一一份，容器释放时一起释放 |
| `CreateScope()` 出来的作用域 | 每个作用域各一份，随该作用域释放 |
| Singleton 内部注入 Scoped 依赖 | 拿到根作用域那一份（单例的生命周期就是根作用域） |

这与 Autofac 原生行为一致（根 `ILifetimeScope` 本来就是作用域），
也与 DryIoc 官方为同一场景提供的 `ScopedOrSingleton` 等价：**从根解析 Scoped 不是错误，
而是「拿到全局那一份」**。早期版本在根上解析 Scoped 一律抛 `InjectionException`，
并在两个后端的 `Resolve`/`ResolveOptional` 与激活上下文四条路径上装守卫；
根变成作用域后这套守卫（`AutofacScopedGuard`、`DryIocScopedGuard`、Scoped 类型集合、
固定作用域 tag）已全部删除——根与子作用域共用同一套释放句柄，见 §4.6。
固定 tag 还带来一个副作用：Autofac 会拒绝祖先链上出现重复 tag 的作用域，
于是「作用域里再开作用域」会直接抛异常；现在改用匿名 tag。

代价（刻意）：**单例捕获的 Scoped 是根作用域那一份**，它比任何请求作用域都长寿。
在 ASP.NET Core 里这等价于「单例缓存的 Scoped 服务跨请求共享」——若那是 `DbContext`
之类的每请求状态，行为一定是错的。需要每请求一份时注入 `IContainer`（或
`IServiceScopeFactory`）按需开作用域，不要直接把 Scoped 塞进单例。
框架不禁止这种写法，是因为它与两个后端原生的容器语义一致，禁止反而要额外发明一套规则。

#### 实例唯一性由框架自己保证（仅 DryIoc）

Autofac 直接用 `InstancePerLifetimeScope`，根作用域天然存在，不需要额外处理。
DryIoc 侧则必须绕开 `Reuse`：

- 一条注册会向多个服务键暴露（无名键、名称键、内部集合键）。若这些键指向同一个
  `Factory`，DryIoc 会用同一个 FactoryID 向 SingletonScope 写两次，解析时抛
  `An item with the same key has already been added`——真实 ASP.NET Core 宿主注册
  Options 配置器时必现。
- 若改成「每个服务键一个独立 Factory」，DryIoc 又会为每个键各建一份实例，
  破坏「同一 Bean 从任何键取都是同一实例」，`IOptions<T>` 这类单例会被创建多次。

因此 DryIoc 后端一律 `Reuse.Transient`，实例缓存交给 `DryIocInstanceStore`：
单例一份、Scoped 按作用域键一份（根用哨兵键）、Prototype 不缓存且创建失败不缓存。
内部集合键、名称键挂在私有包装类型 `InstanceSlot<T>` 上，而不是直接挂在 `T` 上——
DryIoc 的 `IEnumerable<T>` 收集器会把 `T` 的**所有**注册（含带键的）都算进去，
辅助键直接挂在 `T` 上会污染框架集合解析。

释放同样自己做：两个后端各有一个轻量句柄（Autofac 的 `AutofacReleaseHandle`、
DryIoc 的 `ScopedReleaseHandle`），先执行 `[PreDestroy]` 等注解回调，再 `IDisposable.Dispose`。
Autofac 侧句柄挂到 `ILifetimeScope.Disposer`，根与子作用域共用同一路径；
DryIoc 侧由 `DryIocInstanceStore` 按作用域键缓存并在 `ReleaseScope` 时移除实例，
容器释放时 `DryIocContainerView` 先释放上下文，再回调 `releaseSingletons`。

### 5.7 `[Lazy]` 与 `[PostConstruct]` 的组合

- `[Lazy]` 只影响**是否参与 eager 预实例化**，不改变生命周期：仍是 Singleton，仍只创建一次。
- `[PostConstruct]` 是激活流程的一部分，因此在**首次解析时**执行，而不是启动时。
- 顺序仍是「构造 → 注入 → 后置处理器.Before → `[PostConstruct]` → InitMethod → 后置处理器.After」。
- 因此 `[Lazy]` + `[PostConstruct]` 的组合含义是「第一次用到时才创建并初始化」，
  适合启动耗时长、或依赖运行期才就绪资源的组件。

对照 `Autofac.Annotation`：它需要 `AutoActivate = true` 才会启动即创建（默认 transient 懒加载）；
本项目默认 Singleton + eager，所以没有 `AutoActivate` 特性，要懒加载才写 `[Lazy]`。

## 6. 配置与表达式

### 6.1 配置源

公开 API 只用自定义的 `IConfigurationView`（两个成员：`GetValue` + `GetChildKeys`），
`Microsoft.Extensions.Configuration` 的适配层（`MicrosoftConfigurationView`、`AddMicrosoftSources`）
**编在门面 `SharpBoot.dll` 内**（命名空间 `SharpBoot.Configuration.Microsoft`）。

适配层不再单独发包：四个后端/宿主包若各自内嵌它，同一类型会出现在多个程序集里导致 `CS0433`。
代价是门面依赖 `Microsoft.Extensions.Configuration.*`，这是刻意接受的取舍（见 §1）。
不引用适配层的项目仍可只用自己的配置视图：`IConfigurationView` 与门面其余部分是独立的。

`[PropertySource]` 的加载是**可插拔**的：门面只维护「标识 → 加载委托」的注册表（`PropertySourceResolver.AddProvider`），
不自己读文件。文件、内嵌资源、第三方配置系统各自由对应加载器注册进来；未命中特定标识时回退到 `*` 默认处理器。
其中 `.env` 由门面自带的零依赖解析器 `DotEnvConfigurationView` 处理（`PropertySourceResolver.AddDotEnv`）。

`Order` 为 `int?`：不填时按声明顺序排列（后声明者覆盖先声明者），填了则按值升序叠加。
来源不可用时按 `Optional` 决定是报错还是跳过。

### 6.1.1 强类型绑定

`ConfigurationBinder.Bind(view, prefix, type)` 把配置绑定到强类型对象：

- 属性名与键按 `:` 分段匹配，大小写不敏感；层级分隔符 `:` / `.` / `__` 等价。
- **键在视图层做归一化**，因此短横线与下划线也互认：`storage.retry-count`、
  `storage.retryCount`、`storage:RETRY_COUNT` 都绑定到属性 `RetryCount`（对齐 Spring relaxed binding）。
  - 精确写法优先；同时存在 `retry-count` 与 `retryCount` 时各命中自己，不会串。
  - `:` 从不被忽略：`app.name` 与 `appname` 是两个不同的键。
  - 落在 `InMemoryConfigurationView` / `MicrosoftConfigurationView` / `DotEnvConfigurationView` 三层视图里，
    因此强类型绑定与 `[Value]` 占位符**同时**获得该能力，不需要各自实现。
  - 环境变量层例外：它只有「按键取值」的委托、无法枚举，因此仍要求 `app.retryCount` → `APP_RETRYCOUNT`
    这类标准转换，不做宽松兜底（与 Spring 的环境变量行为一致）。
- 嵌套对象递归绑定；集合支持「逗号分隔标量」与「按下标组织的子节点」两种写法。
- 缺失的属性保留类型默认值，不报错（宽松绑定）。
- 标了 `[ConstructorBinding]` 时走构造器绑定，参数名对应配置键。
- **有任何转换失败即整体失败**，不返回「半绑定」实例——错值应该在启动期炸掉，而不是让应用带着默认值静默运行。
- `ignoreUnknownFields = false` 时把配置中存在但目标类型没有对应成员的键报出来。

**编排方式**：标了 `[ConfigurationProperties]` 的类由激活器直接绑定构造，不走构造器注入路径。
`EnableConfigurationProperties` 显式列出的类型即使不在扫描范围内也会被补成绑定组件；
未标 `[ConfigurationProperties]` 的被忽略并告警（`SB1042`）。

`ValidateOnStart = false` 时绑定失败只记警告并返回成员为默认值的空实例——这是唯一允许「带着坏配置启动」的开关，默认关闭。

### 6.1.2 环境变量

`[Value]` 的 `EnvironmentVariableMode` 三态由 `EnvironmentConfigurationView.Wrap` 实现，
本质是「把环境变量层插到叠加链的最低端或最高端」：

| 模式 | 叠加位置 |
|---|---|
| `Never` | 不插入 |
| `Fallback` | 链首（优先级最低） |
| `Override` | 链尾（优先级最高） |

环境变量名支持原名直查与标准转换（`app.name` → `APP_NAME`）两种写法。

### 6.2 占位符 `${...}`

- `"${key}"` 取配置值。
- `"${key:default}"` 取不到时用默认值。
- **递归解析**：值里还能再有占位符；带循环检测，命中即抛异常并给出环路。
- 整体只有一个占位符时**按目标类型转换**（`int`/`bool`/`List<T>`/`Dictionary<,>`/枚举/`TimeSpan` 等），与文本混排时按 `string` 处理。
- 环境变量模式三选一：`Never` / `Fallback`（配置优先）/ `Override`（环境变量优先）。
- 解析失败：`IgnoreUnresolvablePlaceholders=true` 返回 `null`，否则抛异常，消息包含目标成员、键名与已尝试的配置源。
- 冒号作路径分隔符的笔误会被拦下（见 §6.2.1 末尾），不再静默注入默认值。

### 6.2.1 复杂对象与集合形态

`[Value]` 不只有「文本 → 标量」一条路：**当整串只有一个 `${key}`、且目标类型无法由字符串构造时，改为按配置节绑定**
（复用 `ConfigurationBinder`，不引入任何配置库依赖）。

判定顺序（保持既有行为不变）：

1. 目标类型能由字符串构造（`int`、`List<int>` 等）**且**键是叶子值 → 走原有的文本/逗号转换。
2. 否则若目标类型可绑定 → 走配置节绑定。

因此下面这些都能直接注入：

```csharp
[Value("${net.primary}")]   EndpointOptions Primary              // 实体：appsettings 里是嵌套节点
[Value("${net.endpoints}")] List<EndpointOptions> Endpoints      // 实体集合：按下标节点
[Value("${net.tags}")]      IReadOnlyList<string> Tags           // 只读列表：下标节点
[Value("${net.ports}")]     IList<int> Ports                     // 接口列表：逗号或下标
[Value("${net.named}")]     IReadOnlyDictionary<string, EndpointOptions> Named
```

支持的形态：

| 声明 | 文本转换（逗号） | 节绑定（子节点） |
|---|---|---|
| `T[]` / `List<T>` | ✅ | ✅ |
| `IList<T>` / `ICollection<T>` / `IEnumerable<T>` | ✅ | ✅ |
| `IReadOnlyList<T>` / `IReadOnlyCollection<T>` | ✅ | ✅ |
| `Dictionary<string,V>` / `IDictionary<string,V>` / `IReadOnlyDictionary<string,V>` | ❌ | ✅ |

**JSON 数组与「按下标对象」等价**：Microsoft 的配置提供者把数组展平成 `<path>:0`、`<path>:1`
子节点，视图层看到的与手写 `{"0": ...}` 完全相同，因此绑定器只需实现「下标子节点」一种形态，
数组自然可用（含对象数组与 `int[][]` 这类嵌套数组）。这也是推荐写法。

约定与限制：

- 集合统一返回 `List<T>`：它同时满足上面所有列表接口，因此声明成接口也能直接赋值。
- 字典**键必须是 `string`**：配置的层级结构天然是「名字 → 节点」，非字符串键无法从节点名可靠还原。
  声明 `Dictionary<int, T>` 会绑定失败并说明原因，不会静默返回空字典。
- 绑定失败与「键不存在」同一处理：先 `DefaultValue`，再 `IgnoreUnresolvablePlaceholders`，最后抛异常。
- 绑定是**整体成功或整体失败**，不返回半绑定实例（与 §6.1.1 一致）。

**占位符的冒号陷阱**：`${a:b}` 的 `:` 是默认值分隔符，不是路径分隔符（与 Spring 一致）。
写成 `${app:name}` 会被解析成「键 `app`，默认值 `name`」。路径请用点号（`${app.name}`），
视图层三种层级分隔符等价。

这种笔误会被**明确拦下**而不是静默错值：当下面四条同时成立时抛 `InjectionException`，并给出点号写法提示：

1. 键取不到值；
2. 声明了默认值，且默认值不含 `:`（含冒号时无法区分路径与复杂默认值）；
3. `键:默认值` 拼起来恰好是真实存在的配置键。

其中第 3 条提供「本意就是该路径」的直接证据，因此 `${app.name:unknown}` 这类合法默认值不受影响
（`app:unknown` 不是真实键）。

### 6.2.2 `.env` 文件

`DotEnvConfigurationView` 是**零依赖**的 dotenv 解析器：不碰任何配置库，只做纯文本解析。

- 语法：`KEY=VALUE`、`#` 注释（整行与行尾）、可选 `export` 前缀、单/双引号、
  双引号内 `\n` `\t` `\"` `\\`、值中 `${NAME}` 引用同文件先前定义的键。
- 键查找三级：先原名（大小写不敏感），再按 `app.name → APP_NAME` 标准转换，最后宽松匹配
  （忽略 `-` 与 `_`）。因此 `APP_NAME=booking` 能被 `${app.name}` 命中。
- 接入方式：`new PropertySourceResolver().AddDotEnv(basePath)` 注册 `*.env` 加载器；
  `AddMicrosoftSources` 也已调用它，用 `asSharpBootView` 的路径不需要额外配置。
- 文件不存在时返回 `null`，由 `[PropertySource(..., Optional = true)]` 决定报错还是跳过。

### 6.3 表达式 `#{...}`

自研 SpEL 兼容子集，藏在 `IExpressionEngine` 后面，**不以 `Spring.EL 1.0.5` 为运行时依赖**（该包 2020 年后无维护）。

- `"#{expr}"`：整串求值，结果按目标类型转换。
- `"abc-#{expr}-def"`：文本模板，表达式结果拼成字符串。
- `${}` 先于 `#{}` 处理，因此 `#{}` 里可以嵌套 `${key}`。
- 支持从容器取 Bean，并可与 `[Qualifier]` 组合。

安全：`ExpressionOptions` 控制允许的类型/命名空间、是否允许 `T()`、`new`、静态成员调用、最大长度与深度。默认**拒绝**任意静态调用（Spring 的 `T(java.lang.Runtime)` 类风险在 .NET 同样成立）。

### 6.3.1 安全策略

`ExpressionOptions` 的默认值（刻意保守）：

| 项 | 默认 | 说明 |
|---|---|---|
| 允许类型 | Math / Convert / Guid / DateTime / DateTimeOffset / TimeSpan / Decimal / String / StringBuilder | **不放开整个 `System` 命名空间** |
| 允许命名空间 | `System.Collections.Generic` | 纯数据结构 |
| `AllowStaticCall` | `true` | 但**只能在白名单类型上**发生 |
| `AllowConstruction` | `true` | 同样受类型白名单约束 |
| `AllowTypeReference` | `true` | `T(...)` 只解析，不校验白名单 |
| `AllowBeanReference` | `true` | `@bean` 查的是「已注册的 Bean」，不由类型白名单控制 |
| `MaxLength` / `MaxDepth` | 4096 / 64 | 防止超长与深嵌套表达式 |

关键决定：**默认不放开整个 `System` 命名空间**。
早期版本写过 `AllowNamespace("System")`，那样 `System.IO.File`、`System.Diagnostics.Process`、
`System.Reflection.Assembly` 全部可达，等于没有策略——逐个类型列举才是有意义的白名单。

`@bean` 引用不走类型白名单：安全边界是「应用注册了哪些 Bean」，
这是应用自己的决定，不是表达式的类型访问策略。

### 6.3.2 模板求值顺序

`${}` 与 `#{}` 的处理顺序不可交换：

```
原文 → 递归替换 ${} → 求值 #{} → 按目标类型转换
```

原因是 `.${cond}` 是「取集合最后一个匹配」的运算符。
如果先把 `#{}` 交给表达式引擎，`${` 会被误认成集合运算符而不是配置占位符。

模板结果的类型规则：

- 整串只有**一个** `#{}` 且无字面量 → 返回表达式原始值，按目标类型转换（`#{2+3}` → `int 5`）。
- 含字面量或多段 → 拼成字符串（`n=#{2+3}` → `"n=5"`）。

一个易错点：`#{${app.name}}` 里替换后是 `#{demo}`，会被当成「根对象上的 `demo` 标识符」而不是字符串。
字符串值要写在单引号里：`#{'${app.name}'}`。这与 SpEL 一致。


已实现的语法（`SharpBoot.Expressions`）：

| 类别 | 支持 |
|---|---|
| 字面量 | 单引号字符串（`''` 转义）、十进制/十六进制整数、浮点（含指数与 `d/m/f/l` 后缀）、`true`/`false`/`null` |
| 变量 | `#root`、`#this`、`#name`，并支持 `#name = value` 赋值 |
| 成员访问 | 属性/字段链 `a.b.c`（忽略大小写）、索引 `a[0]`、`map['k']`、字符串下标 |
| 方法调用 | 实例 `a.M(x)`、裸调用 `M(x)`（在根对象上）、静态 `Type.M(x)` 与 `T(Type).M(x)` |
| 类型与构造 | `T(System.DateTime)`、`new Type(args)`（含无参构造） |
| 内联集合 | 列表 `{1, 2, 3}`、字典 `#{'a': 1}` |
| 集合运算 | 筛选 `.?{cond}`、投影 `.!{expr}`、首个 `.^{cond}`、末个 `.${cond}`，内部 `#this` 指当前元素 |
| 聚合 | `count()` `sum()` `average()` `min()` `max()` `nonNull()` `distinct(keepNull?)` `sort()` |
| Bean 引用 | `@beanName`、`@(TypeName)`，可继续取成员 |
| 裸标识符 | 按根对象上的属性或字段取值 |
| 算术 | `+ - * / % ^`，数值提升 `int → long → decimal → double`；`+` 支持字符串拼接与日期运算 |
| 关系 | `< <= > >= == !=`，支持数值、字符串（序数比较）、同类型 `IComparable` |
| 逻辑 | `and &&`、`or ||`、`xor`、`not !`，与或短路 |
| 关系运算符 | `in`（集合/字符串）、`like`（`% _ * ?` 通配）、`matches`（正则，带 1 秒超时）、`between`、`is` |
| 其它 | 三元 `?:`、表达式列表 `(a; b; c)` |

数值提升的一个决定：不引入 `float`，浮点字面量统一是 `double`，`decimal` 优先于 `double`。
这样 `0.1 + 0.2` 的行为与「配置里写了小数」的直觉一致，且金额不会意外降级。

重载决议的一个决定：**只有数值之间允许提升**，字符串不会隐式转成其它类型。
否则 `Pick(7)` 与 `Pick('x')` 这类重载会出现「两个都能接受」，结果取决于反射顺序。
无法唯一确定时报错并列出候选，而不是随便挑一个。

聚合与实例方法的一个决定：**聚合函数名优先于同名实例方法**。
`List<T>` 自带 `Sort()`，但它返回 `void`，在表达式里毫无用处；
把 `.sort()` 按聚合处理才符合「对集合做运算」的预期。
静态调用（`Math.Max`）走静态解析分支，不受影响。

`${}` 与 `#{}` 的顺序依然重要：`.${cond}` 是「取最后一个匹配」运算符，
因此模板层必须**先**替换 `${key}` 再交给表达式引擎，
否则配置占位符会被误当成集合运算符。这是 docs/decisions.md §6.4 的顺序约束在语法层的一个具体原因。

至此 `.8` 的语法范围全部实现，剩余工作是把它接到 `[Value]` 与条件表达式上（`.9`）。



AOT 模式：占位符、字面量、运算符可用；`T()` / `new` / 静态成员默认禁用。

### 6.4 优先级

```
最外层：${} 递归替换
其次：#{} 表达式求值（可出现在字符串任意位置）
最后：类型转换
```

## 7. AOP

### 7.1 只支持接口代理

- 运行时用 BCL 的 `System.Reflection.DispatchProxy`，**不引入 Castle.Core**。
- **不做类代理**，也不做编译期源码生成代理。
- 目标类型没有接口时：跳过代理，输出一条诊断，不抛异常。
- 后果（必须写进 README）：`@Transactional`、`@Cacheable` 这类注解只能作用于**有接口的服务**，或直接标在接口方法上。

### 7.2 通知顺序（我们自己的规格）

单个切面、`[Order]` 值相同（同一 group）时：

```
Around 进入
  Before
    目标方法
  AfterReturning（正常返回时）
  AfterThrowing（抛异常时）
  After（finally，两条路径都执行）
Around 退出（可改写返回值，也可吞掉异常）
```

多个切面按 `[Order]` 升序，值小者在外层。自调用（`this.Method()`）不经过代理，这一行为写进文档并用测试固化。

链的实现方式（`SharpBoot.Aop`）：

- `AspectAdvices` 提供五种通知原语，各自实现上述语义，链构建只负责排序。
- 通知共享一份调用状态（参数数组、返回值、异常），因此「Around 改参数、AfterReturning 读返回值」能互相看到。
- `Arguments` 是**可写数组**（对齐 Spring 的 `JoinPoint.getArgs()`），改元素即改实参。
- 目标方法抛出的 `TargetInvocationException` 会被剥开，通知与调用方看到的是真实异常。
- 同步方法上的异步通知链用 `GetAwaiter().GetResult()` 阻塞，**不切线程池**：切线程会改变 `SynchronizationContext` 语义，在 UI 或旧 ASP.NET 管道里可能死锁。


### 7.3 `DispatchProxy` 的已知边界（必须实测确认，见 spike）

实测结论与能力矩阵见 [docs/aop-proxy.md](aop-proxy.md)。要点：

- **类代理不可用**：非接口类型抛 `ArgumentException`（不是 `NotSupportedException`），`IProxyFactory` 须自行按 `IsInterface` 判断。
- **代理基类必须 public 且非 sealed**，否则 `Create` 直接失败。
- **泛型接口闭合为具体类型可以代理**；只有把**开放泛型定义**当接口类型时才失败。因此开放泛型注册需要在解析到闭合类型时再创建代理。
- 不拦截 `object` 成员（`ToString`/`Equals`/`GetHashCode`）—— 切面对这三个无效，需写入文档。
- 一次调用只代理一个接口，多接口实现需按服务接口分别创建。
- ref/out 参数正常传递。
- **性能**：直调约 4.6 ns，代理拦截约 85 ns，**约 19–21 倍**。每次调用固定分配 `object[]` 并反射转发，这是结构性的；预编译委托能省掉反射部分。
- `RuntimeFeature.IsDynamicCodeSupported == false` 时不做自动降级（AOT 不在支持范围），`NullProxyFactory` 仅用于用户显式关闭代理。

### 7.4 Pointcut 语法

AspectJ 子集：

```
execution([modifiers] ret [declaringType.]method(params) [throws T])
within(typePattern)
@annotation(attrType) | @within(attrType) | @target(attrType)
args(typePattern, ...)
bean(namePattern)
true()
```

- 通配：`*` 单段任意字符，`..` 任意参数/任意包层级，`+` 子类型。
- 组合：`&&`、`||`、`!` 与括号，也接受 `and`/`or`/`not`。
- 匹配在启动期预编译成「类型 → 方法」索引，运行期只查表。
- **兼容入口**：`[Pointcut(Class="*Service", Method="Get*")]` 这类 SQL-Like 属性写法保留，内部翻译成等价表达式，方便从 `Autofac.Annotation` 迁移。
- `modifiers`（`public` 等）允许出现但被忽略：本框架只代理接口方法，可见性已由代理层确定。
- `@annotation(Audited)` 与 `@annotation(AuditedAttribute)` 等价：注解类型按 .NET 约定带 `Attribute` 后缀，两种写法都接受。

实现要点：

| 类 | 职责 |
|---|---|
| `PointcutLexer` | 切分记号，记录「前面是否有空白」 |
| `PointcutParser` | 优先级：`!` > `&&` > `||` |
| `PointcutMatcher` | 把语法树作用到 `PointcutTarget`（方法 + 声明类型 + Bean 名） |
| `SqlLikePointcutTranslator` | 老库属性写法 → 等价表达式 |

**空白必须保留为一个标记。** `execution(* Submit(..))` 里返回类型与方法名只用空白分隔，
而 `My.Ns.Service` 里各段用点连接。词法层丢弃空白后两者无法区分，
因此每个记号携带 `PrecededBySpace`，语法层据此判断模式边界。

`within` 同时用于类型匹配与三元组 `@within` 的区分：前者匹配声明类型，后者检查注解。
`@target` 则沿继承链检查运行时类型——这是它与 `@within` 的唯一区别。

### 7.5 织入位置与通知方法签名

**织入点**（`AspectWeaver`，引擎侧、与后端无关）：

| 位置 | 原因 |
|---|---|
| 注入（构造器/属性/字段/注入方法） | 依赖也必须拿到代理，否则切面只对 `container.Resolve` 生效 |
| 集合注入（`IEnumerable<T>` 的每个元素） | 集合是常见入口，漏掉等于 AOP 半残 |
| 应用层解析（`AopContainerView` 装饰器，含子作用域） | `app.Container.Resolve<T>()` 不经过激活器 |

**不能织入的位置**（都有明确理由，写进 README）：

- 按实现类型解析（`Resolve<OrderService>()`）：不做类代理，只在类型完全没有公开接口时记 `SB1002`。
- `Lazy<T>` / `ObjectFactory<T>` 内部：它们延迟到首次访问才解析，返回值是包装器本身。
- `ResolveOptionalByName`：调用方只给名字，没有服务类型，无法选代理接口。

**通知方法签名**（与 `AspectAdvices` 的原语一一对应，参数可省略）：

| 通知 | 方法签名 |
|---|---|
| `[Before]` / `[After]` / `[AfterReturning]` | `void M()` 或 `M(IAspectInvocation)`，返回 `Task`/`ValueTask` 亦可 |
| `[Around]` | `Task<object?> M(IAspectInvocation, Func<Task<object?>> proceed)`；**没有 `proceed` 参数时按 Before 处理**（执行后继续），避免无意短路 |
| `[AfterThrowing]` | `M(Exception)` / `M(IAspectInvocation)` / `M(IAspectInvocation, Exception)`，`ExceptionType` 来自特性 |

顺序值为 `切面顺序 × 10 + 种类序号`，种类序号 Around=0、Before=1、After=2、
AfterReturning=3、AfterThrowing=4——序号小者在外层，于是自然得到 §7.2 的顺序。
未显式声明顺序时继承 `[Aspect(Order)]`；同一 `GroupName` 的通知挂到对应切入点上。

**代理一致性**：代理按「目标实例 + 服务接口」记忆化（`ConditionalWeakTable`），
因此单例在注入侧与容器侧拿到同一个代理；同一实现暴露多个接口时每个接口一个代理，
但底层目标实例仍是同一个。

**`[IgnoreAop]`**：类级无 `Targets` 排除全部切面；有 `Targets` 只排除指定切面类型；
方法级同理，只影响该方法的通知。切面类自身不参与织入，解析切面实例期间关闭织入以避免递归。

## 8. 与 `Autofac.Annotation` 的刻意差异

| 项 | `Autofac.Annotation` | SharpBoot |
|---|---|---|
| 默认生命周期 | Transient | **Singleton**（对齐 Spring） |
| 单例实例化时机 | 懒 | **eager**，`[Lazy]` 可跳过 |
| 代理 | Castle，类 + 接口 | **仅接口**，`DispatchProxy` |
| 表达式 | 已删除（README 明示），残留注释与测试 | **自研 SpEL 子集 + 模板** |
| 拼写 | `PreDestory` | `PreDestroy` |
| 按名注入 | `Component.Key` | `[Qualifier]` / `Bean.Name` |
| 程序集发现 | 默认加载输出目录全部 DLL | **只接受显式列表/`[ComponentScan]`** |
| XML 配置 | 已移除 | 不支持 |
| Config 类自调用 `@Bean` 方法 | 子类代理拦截，返回单例 | **不拦截**，返回新实例；用分析器与启动诊断提示 |
| 条件求值时机 | 类级在注册前、`@Bean` 级在 Build 期 | 统一按注册顺序即时求值，保证 `OnBean`/`OnMissingBean` 可预期 |
| 循环依赖 | 属性环靠半成品实例 | **一律报错**（`Lazy<T>` 无法打破构造器环，见 §5.3） |
| AOT | 不承诺 | **不承诺**，且不为其付改造代价 |

## 9. 明确不做

1. 类代理、编译期代理生成（`[Transactional]` 用于无接口类属于不支持场景）。
2. 循环依赖，含属性/字段环（见 §5.3）。
3. 全目录程序集扫描（只接受显式程序集列表或 `[ComponentScan]`）。
4. XML 配置。
5. `net6`/`net7` 支持。
6. 以 `Spring.EL` 作为运行时依赖。
7. `@Configuration` 类的子类增强（CGLIB 等价物）。
8. **NativeAOT 与裁剪**（见 §10）。

## 10. AOT：不做目标

**NativeAOT 与裁剪不是本框架的目标。** 需要 AOT 的场景请直接使用其它 DI 方案。

理由：本框架的核心价值是「扫描程序集 + 反射装配」，这两件事与裁剪天然对立——裁剪器看不到反射发现的类型，会把这些类型删掉；`Assembly.GetTypes`、`MakeGenericType`、`DispatchProxy` 在 NativeAOT 下都会失败。若为 AOT 付代价，要么放弃扫描（对「重量级开发」场景是倒退），要么在几百处打 `UnconditionalSuppressMessage` 并在运行期用守卫把功能关掉（代码噪音大且不可验证）。

因此：

- 不设 `IsAotCompatible` / `IsTrimmable`，不启用 AOT/裁剪分析器。
- 不写 `UnconditionalSuppressMessage`、`RequiresUnreferencedCode`、`RequiresDynamicCode`。
- 不为 AOT 设计「降级模式」（表达式能力位、代理 no-op 之类的运行期开关不为此存在）。
- `NullProxyFactory` 仍保留，但定位是「手动指定时不代理」，不是 AOT 自动降级。
- `docs/aot.md` 不再维护。

若将来确实需要 AOT，正确方向是编译期源码生成器（生成注册清单与静态代理），那是独立的大工程，不在当前路线图内。
