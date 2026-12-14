# 使用说明

每个功能一节，每节都给出可直接编译运行的示例。所有示例都基于 `net8.0`/`net10.0` + C# 12。

> 文中的 `app` 指 `SharpBootApplication`（`SharpBootBuilder.Build()` 的返回值，
> 实现 `IDisposable` / `IAsyncDisposable`，务必 `using`）。
>
> 设计与取舍的理由见 [decisions.md](decisions.md)；本文只讲「怎么用」。

---

## 目录

1. [安装与最小示例](#1-安装与最小示例)
2. [DI 全流程与执行顺序](#2-di-全流程与执行顺序)
3. [组件声明](#3-组件声明)
4. [扫描范围](#4-扫描范围)
5. [注入](#5-注入)
6. [`[Value]` 配置注入](#6-value-配置注入)
7. [`[ConfigurationProperties]` 强类型绑定](#7-configurationproperties-强类型绑定)
8. [配置源](#8-配置源)
9. [生命周期](#9-生命周期)
10. [作用域与容器自注入](#10-作用域与容器自注入)
11. [`[Order]` 与 `[DependsOn]`](#11-order-与-dependson)
12. [`[Primary]` 与多候选](#12-primary-与多候选)
13. [条件装配](#13-条件装配)
14. [自动配置](#14-自动配置)
15. [AOP](#15-aop)
16. [表达式 `#{}`](#16-表达式-)
17. [模块与动态注册](#17-模块与动态注册)
18. [启动钩子与 Bean 后置处理器](#18-启动钩子与-bean-后置处理器)
19. [宿主集成（Generic Host / ASP.NET Core）](#19-宿主集成generic-host--aspnetcore)
20. [诊断、日志与装配报告](#20-诊断日志与装配报告)
21. [已知限制](#21-已知限制)

---

## 1. 安装与最小示例

```bash
# 控制台 / 类库：只要一个包
dotnet add package Sevencat.SharpBoot

# Web / Generic Host：再加宿主包（IConfiguration 桥接 + AddDotEnv）
dotnet add package Sevencat.SharpBoot
dotnet add package Sevencat.SharpBoot.Host
```

> 门面**零 NuGet 依赖**，自带容器后端。`.env` 由门面自带的 `DotEnvConfigurationView` 处理，
> 不需要宿主包；要读 `appsettings.json`、环境变量或命令行时，自己引用对应的
> `Microsoft.Extensions.Configuration.*` 包构建 `IConfiguration`，再加上 `Sevencat.SharpBoot.Host`
> 做桥接（见 §8）。

```csharp
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Engine;

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)   // 扫哪些程序集
    .Build();                                   // 立刻构建 + 预创建单例（默认用内置后端）

using (app)
{
    var greeter = app.Resolve<IGreeter>();   // 按类型
    Console.WriteLine(greeter.Greet());
}

[Component]                                  // 声明为受管组件
public sealed class Greeter : IGreeter
{
    public string Greet() => "hello";
}

public interface IGreeter { string Greet(); }
```

**后端是可选配置**：不调用 `UseBackend` 时使用内置实现（`SharpBootContainerBackend`）。
只有接入自定义后端时才需要显式设置：

```csharp
var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .UseBackend(activator => new MyContainerBackend(activator))   // 自定义实现
    .Build();
```

`Build()` 会做四件事：扫描 → 注册 → 构建容器 → **预创建所有非 `[Lazy]` 单例**（让配置错误在启动期暴露）。

---

## 2. DI 全流程与执行顺序

这一节把所有相关顺序一次讲清，全部经规格测试固化（`DiFlowTests`）。

### 2.1 启动：七个阶段

```
① 扫描          ComponentScanner.Scan
                  ↳ 读 [ComponentScan]、SharpBoot.imports，产出组件描述 + 排序后的自动配置
② 模块          IocModule.Configure
                  ↳ 可提前登记，让后续组件的条件能看到它们
③ 阶段一       用户组件逐条求值条件并注册
                  ↳ OnBean / OnMissingBean 只看到「此前」的注册
④ 导入注册器    IImportBeanDefinitionRegistrar.RegisterBeanDefinitions
⑤ 阶段二       自动配置逐条求值条件并注册
                  ↳ 能看到阶段一的全部注册（实现「默认实现 + 用户覆盖」）
⑥ 现成实例     AddInstance 登记的实例最后注册，可覆盖同名组件
⑦ 后端 Build() 容器成型
```

`Build()` 返回之后还有三步，仍属于启动：

```
⑧ 预实例化      所有非 [Lazy] 单例（真正常见的耗时点）
⑨ 启动钩子      IOrderedStartable，按 Index 升序
⑩ 返回 app      此时应用就绪
```

`IBeanPostProcessor` 在第 ⑦ 步之后才从容器解析（因为处理器本身也是 Bean），
第 ⑧ 步的每个组件都会经过它。

### 2.2 单个组件的流程是「原子」的

这一点最容易误解。**不是**「先全部构造，再全部初始化」，而是每个组件完整走完才轮到下一个：

```
组件 X：
  1. 构造（先递归解析其依赖，依赖会完整走完这套流程）
  2. 注入属性 / 字段 / [Autowired] 方法
  3. 所有 IBeanPostProcessor.BeforeInitialization（按 [Order] 升序）
  4. [PostConstruct]
  5. InitMethod
  6. 所有 IBeanPostProcessor.AfterInitialization（按 [Order] 升序）
  7. 就绪 → 返回给容器
```

实测（`[Order(-1)]` 的组件最先，后置处理器 A 的 `Order=1`、B 的 `Order=2`）：

```
 1. Earliest.ctor
 2. A.Before(FlowEarliest)        ← 后置处理器按 Order 升序
 3. B.Before(FlowEarliest)
 4. Earliest.PostConstruct        ← 在全部 Before 之后、全部 After 之前
 5. A.After(FlowEarliest)
 6. B.After(FlowEarliest)
 7. First.ctor                    ← 上一个组件完全结束后才开始下一个
 8. A.Before(FlowFirst)
 9. B.Before(FlowFirst)
10. First.PostConstruct
11. A.After(FlowFirst)
12. B.After(FlowFirst)
13. Second.ctor(dep First)
...
19. StartA.Start                  ← 启动钩子在全部预实例化之后
20. StartB.Start
```

### 2.3 依赖先完成「全流程」，再构造依赖者

这是第 2.2 条的直接推论，但值得单独强调：

```
First.PostConstruct   →  Second.ctor
```

即 `Second` 的构造器执行时，它拿到的 `First` **已经跑完 `[PostConstruct]`**，处于完全可用状态。
这解决了「构造器里用了依赖，但依赖还没初始化」这类顺序 bug。

推论：依赖链上的耗时是叠加的。`A → B → C` 的启动耗时 ≈ 三者初始化之和。

### 2.4 多个组件之间的顺序

组件之间按 `[Order]` 排序（`Order` → 程序集名 → `MetadataToken`），
但**依赖会插队**：被依赖者永远先创建，即使它的 `[Order]` 更大。详见 §11。

### 2.5 后置处理器在多组件间的表现

- **每个组件都会经过所有后置处理器**（除非组件本身就是后置处理器——不会被自己处理）。
- `Before` 阶段所有处理器按 `[Order]` 升序执行，然后才进 `[PostConstruct]`。
- `After` 阶段同样按升序，此时组件已完全初始化。
- 处理器返回 `null` 表示不替换；返回其它实例则替换，且替换结果会传给后续处理器。

```csharp
[Component]
[Order(1)]                                   // 越小越先执行
public sealed class AuditProcessor : IBeanPostProcessor
{
    public object? BeforeInitialization(object instance, ServiceKey serviceKey) => null;
    public object? AfterInitialization(object instance, ServiceKey serviceKey) => null;
}
```

### 2.6 关闭：分生命周期销毁

```
app.Dispose()
  → 单例按「创建顺序的逆序」逐个执行 [PreDestroy] → DestroyMethod → 容器释放 IDisposable

scope.Dispose()
  → 该作用域内的 Scoped 实例执行 [PreDestroy] → DestroyMethod → 容器释放 IDisposable
```

实测：创建顺序 `C → A → B`，单例销毁顺序 `B → A → C`。

- 单个回调失败只记 `SB1017` 诊断，**不中断**其它资源释放。
- 重复 `Dispose()` 只执行一次销毁。
- **原型不执行销毁回调**，容器也不释放它的 `IDisposable`——与 Spring 一致，
  需要清理的短命对象请自行 `using`。

### 2.7 一次完整的时间线（含配置与 AOP）

```
Build()
 ├─ 扫描 → 注册 → 建容器
 ├─ 包装容器视图（AOP 代理 → 容器自解析）
 ├─ 解析 IBeanPostProcessor 列表
 ├─ 对每个非 [Lazy] 单例：
 │    ├─ 激活器构造实例（递归解析依赖）
 │    ├─ 属性/字段/[Autowired] 方法注入（[Value] 走配置绑定）
 │    ├─ 后置处理器 Before
 │    ├─ [PostConstruct] → InitMethod → 后置处理器 After
 │    └─ 织入切面代理（按服务接口）
 ├─ 执行 IOrderedStartable（Index 升序）
 └─ 返回 app
```

`[Lazy]` 组件跳过第 ⑧ 步，但**首次解析时走的仍是上面同一套流程**（构造 → 注入 → 回调 → 织入），
因此 `[Lazy]` + `[PostConstruct]` 的含义是「第一次用到时才创建并初始化」。

---

## 3. 组件声明

`[Component]` 是唯一有实际语义的「组件注解」，其余都是它的派生别名，只用于表达意图：

| 注解 | 说明 |
|---|---|
| `[Component]` | 通用组件 |
| `[Service]` | 服务层 |
| `[Repository]` | 持久层 |
| `[Controller]` / `[RestController]` | Web 层（`[RestController]` 继承 `[Controller]`） |
| `[Configuration]` | 配置类；其中 `[Bean]` 方法的返回值也会注册 |

```csharp
[Service]
public sealed class OrderService : IOrderService { }

[Repository("orderRepo")]                     // 同时指定 Bean 名
public sealed class OrderRepository : IRepository { }

[Configuration]
public sealed class AppConfiguration
{
    [Bean]                                     // 方法返回类型即服务类型
    public IClock Clock() => new SystemClock();

    [Bean(Lifetime = BeanLifetime.Prototype)]  // 每次解析新实例
    public IUnitOfWork UnitOfWork() => new UnitOfWork();
}
```

**命名**：`[Service("orderService")]` 显式命名；不写时引擎按类型名推导（首字母小写）。
名称用于 `[Qualifier]` / `[Resource]` 按名注入，也会作为 Bean 在 `app.RegisteredBeanNames` 中的标识。

**`[Bean]` 的注意事项**：

- 方法所在类需标 `[Configuration]`。
- **不对配置类做子类增强**：在配置类内部直接调用自身的 `[Bean]` 方法会得到**新实例**而不是容器单例。
  需要单例请注入，不要 `this.Method()`。

```csharp
[Configuration]
public sealed class BadExample
{
    [Bean] public IClock Clock() => new SystemClock();

    [Bean]
    public IWrapper Wrapper() => new Wrapper(Clock());   // ✗ 这里 Clock() 是新实例
}
```

`[Bean]` 支持异步返回（`Task<T>` 取 `T` 作为服务类型）：

```csharp
[Bean]
public async Task<ICache> CacheAsync() => await Cache.ConnectAsync();
```

---

## 4. 扫描范围

框架**不做隐式程序集发现**，必须显式指定范围，否则 `Build()` 报错。

```csharp
var builder = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)   // 整个程序集
    .Scan(typeof(Program).Assembly, "MyApp.Services")  // 限定命名空间前缀
    .InNamespaces("MyApp")                      // 追加命名空间过滤
    .ScanTypes(typeof(Program));                // 扫描该类型所在程序集 + 应用其 [ComponentScan]
```

或把范围声明在类型上（`ScanTypes` 会读取）：

```csharp
[ComponentScan(Namespaces = ["MyApp.Services"], IncludeReferencedAssemblies = true)]
public sealed class AppMarker { }
```

**默认服务暴露规则**（可被 `ScanOptions` 调整）：

- 实现类自身 + 它实现的**全部公开接口**都会成为服务键，因此按接口或按实现类都能解析。
- 一个实现类上有多个接口时，每个接口都是一个可解析的服务键。

**`[Import]`**：把不在扫描范围内的类型拉进来，或用选择器动态决定：

```csharp
[Component]
[Import(typeof(LegacyService))]                    // 直接列出类型
[Import(typeof(MyImportSelector))]                 // 实现 IImportSelector，注册期决定
public sealed class AppRoot { }

public sealed class MyImportSelector : IImportSelector
{
    public IReadOnlyList<Type> SelectImports(Type importingType)
        => [typeof(FeatureA), typeof(FeatureB)];
}
```

`IImportBeanDefinitionRegistrar` 更强：能拿到 `IRegistrationContext` 做任意登记（含实例与工厂）。
两者都在**注册阶段**实例化，因此要求无参构造，不能用构造注入。

---

## 5. 注入

### 5.1 四种注入位置

```csharp
[Component]
public sealed class Consumer
{
    // ① 构造器：唯一构造器会自动选中，无需注解
    public Consumer(IOrderService orders) => Orders = orders;

    public IOrderService Orders { get; }

    // ② 属性（不需要 public，但必须可写）
    [Autowired] public IClock? Clock { get; set; }

    // ③ 字段（同上；readonly 会被忽略并记诊断）
    [Autowired] internal ILogger? Logger = null;

    // ④ 方法：所有参数在方法调用前解析
    [Autowired]
    public void Initialize(ICache cache, [Value("${app.name}")] string name)
    {
        Cache = cache;
        Name = name;
    }

    public ICache? Cache { get; private set; }
    public string? Name { get; private set; }
}
```

构造器选择规则：

1. 标了 `[Autowired]` 的构造器**优先**；标多个 → 注册期报错。
2. 未标注时选「参数最多」的公开构造器；平手报错并列出候选。

> **字段注入要显式写 `= null`**：编译器看不到反射赋值，在 `TreatWarningsAsErrors` 下会以
> CS0649「从未对字段赋值」报错。属性注入不受影响。

### 5.2 三个等价的注入标记

| 注解 | 说明 |
|---|---|
| `[Autowired]` | Spring 风格，最常用 |
| `[Inject]` | JSR-330，语义完全相同 |
| `[Resource]` | JSR-250，**默认按名称**注入（等价于 `[Autowired] + [Qualifier(成员名)]`） |

```csharp
[Autowired] public IMultiService? ByType { get; set; }        // 按类型（多候选时报歧义）
[Inject]    public ISingleService? Injected { get; set; }
[Resource]  internal IMultiService? byName;                  // 字段名 byName 即 Bean 名
[Resource("beta")] internal IMultiService? Named;            // 显式名称
```

### 5.3 按名称限定 `[Qualifier]`

```csharp
[Component]
public sealed class PaymentService(
    [Qualifier("alipay")] IPaymentGateway gateway,   // 构造参数
    [Qualifier("wechat")] IPaymentGateway backup)
{
    // ...
}
```

名称来自 `[Service("alipay")]` 这类声明，或 `[Bean("alipay")]` 的方法名。

同一实现既有无名键又有名称键——**集合注入只取无名那一份**，按名解析不受影响（见 §13 与 decisions §5.5）。

### 5.4 可选注入

```csharp
[Autowired(Required = false)] public IOptionalFeature? Feature { get; set; }
```

`Required = false` 时解析失败注入 `null`（值类型注入默认值），不报错。

### 5.5 多实现的两种消费方式：集合与映射

同一个接口有多个实现时，有两种注入形态。**它们互补**：集合拿到全部注册，映射按 Bean 名索引。

```csharp
public interface IGateway { string Id { get; } }

[Service("alipay")] public sealed class AlipayGateway : IGateway { public string Id => "alipay"; }
[Service("wechat")] public sealed class WechatGateway : IGateway { public string Id => "wechat"; }
```

**① 集合：只要「有哪些实现」**

```csharp
[Component]
public sealed class Pipeline(IEnumerable<IGateway> gateways)
{
    public IReadOnlyList<IGateway> Gateways { get; } = [.. gateways];
}
```

- 顺序与注册顺序一致（受 `[Order]` 影响，见 §11）。
- 零注册时得到**空集合**，不是 `null`。
- **只有 `IEnumerable<T>` 受支持**：`List<T>` / `IList<T>` / `T[]` 在注入点不可用
  （`T[]` 在容器 API 层可用，属实现细节）。
- 集合元素**已经过 AOP 织入**（拿到的是代理，不是裸实例）。

**② 映射：既要实现、又要知道它叫什么**

对应 Spring 的 `Map<String, T>`：

```csharp
[Component]
public sealed class Router(
    IReadOnlyDictionary<string, IGateway> gateways)      // 键 = Bean 名
{
    public string Route(string name) => gateways[name].Id;
}
```

三种字典声明都可用（返回的都是 `Dictionary<string, T>`，可直接赋值）：

```csharp
IReadOnlyDictionary<string, IGateway> a;   // ✅
IDictionary<string, IGateway> b;           // ✅
Dictionary<string, IGateway> c;            // ✅
```

- 键是 **Bean 名**：`[Service("alipay")]` 用 `alipay`；
  未显式命名时用引擎推导的名字（类型名首字母小写，如 `alipayGateway`）。
- **只收具名注册**：无名键（按类型解析用）与 `[Primary]` 专用键不会出现在结果里。
- 同一实现既在集合里又在映射里时，两者指向**同一个单例**。
- 值也经过 AOP 织入。

运行时直接取（不注入时）：

```csharp
var map = app.Container.ResolveAllNamed<IGateway>();   // IReadOnlyDictionary<string, IGateway>
var byName = app.Container.ResolveOptional<IGateway>("alipay");  // 单个，找不到返回 null
```

> `List<T>` 之类的**集合**注入不支持，但**字典**注入支持——两者是不一样的东西，
> 不要因为「都是集合」而混淆。

### 5.6 延迟与工厂

```csharp
[Component]
public sealed class LazyConsumer(
    Lazy<ISingleService> lazy,                 // 首次访问 Value 才解析，结果缓存
    ObjectFactory<ISingleService> factory)     // 每次 GetObject() 都重新解析
{
    // ...
}
```

两者都可以用来打破「构造器环」以外的顺序问题，但**不能打破构造器循环依赖**（见 §21）。

---

## 6. `[Value]` 配置注入

### 6.1 标量与默认值

```csharp
[Component]
public sealed class Config
{
    [Value("${app.name}")] public string? Name { get; set; }
    [Value("${app.port:8080}")] public int Port { get; set; }          // 写冒号默认值
    [Value("${app.timeout}")] public TimeSpan Timeout { get; set; }
    [Value("${app.enabled:true}")] public bool Enabled { get; set; }
    [Value("#{2 + 3}")] public int Sum { get; set; }                    // 表达式，见 §16
    [Value("n=#{2 + 3}")] public string? Label { get; set; }            // 混合文本 → 拼接为字符串
}
```

支持的类型：基元、`decimal`、`char`、枚举、`Guid`、`TimeSpan`、`DateTime`、
`DateTimeOffset`、可空类型、数组、`List<T>` / `IList<T>` / `IReadOnlyList<T>`（逗号分隔）、字典。

> ⚠ **占位符里的 `:` 是「默认值分隔符」，不是路径分隔符。**
>
> `${a:b}` 的含义是「键 `a`，取不到时用 `b`」——与 Spring 一致。
> 因此**路径必须用点号**，`[Value("${app.name}")]` 才正确；写成 `[Value("${app:name}")]`
> 会被解析成「键 `app`，默认值 `name`」。
>
> 这种写法会被**明确拦下**：当 `app` 取不到值、而 `app:name` 恰好是真实存在的键时，
> 抛 `InjectionException` 并给出正确写法提示，不会静默注入字面量 `"name"`。
>
> 判定条件刻意收得很窄，合法的默认值不受影响：
> `${app.unknown}`（`app:unknown` 不是真实键）照常使用默认值。
>
> 需要 .NET 风格的 `app:name` 作为键时，改成 `app.name`（视图层两种分隔符等价）。

### 6.2 集合：逗号分隔、JSON 数组、按下标对象

三种写法**完全等价**，随便挑：

```csharp
[Value("${net.ports}")] public List<int>? Ports { get; set; }
```

```jsonc
{
  "net": {
    "ports": "1,2,3",                              // 写法一：逗号分隔的标量
    "hosts": ["a.example.com", "b.example.com"],   // 写法二：JSON 数组
    "tags": { "0": "alpha", "1": "beta" }          // 写法三：按下标组织的对象
  }
}
```

**JSON 数组可以**——这是推荐写法。原因：Microsoft 的配置提供者会把数组展平成
`net:hosts:0`、`net:hosts:1` 这样的子节点，因此在视图层与「按下标对象」毫无区别，
绑定器只需认「下标子节点」这一种形态。

已验证的数组场景：

| 声明 | JSON 写法 | 结果 |
|---|---|---|
| `List<string>` / `IReadOnlyList<string>` | `["alpha", "beta"]` | 2 项 |
| `List<int>` | `[8080, 8081]` | 2 项 |
| `List<Endpoint>` | `[{ "host": "a", "port": 1 }, ...]` | 2 个对象 |
| `int[][]` | `[[1, 2], [3, 4]]` | 二维数组 |

```jsonc
{
  "net": {
    "endpoints": [
      { "host": "a.example.com", "port": 7001 },
      { "host": "b.example.com", "port": 7002 }
    ],
    "matrix": [[1, 2], [3, 4]]
  }
}
```

> 用 `InMemoryConfigurationView` 时没有「数组」概念，直接写下标键：
> `["net:hosts:0"] = "a.example.com"`、`["net:hosts:1"] = "b.example.com"`（等价于 JSON 数组）。

### 6.3 复杂对象（整节绑定）

**规则**：整串只有一个 `${key}`，且目标类型**无法**由字符串构造时，走配置节绑定。

```csharp
[Component]
public sealed class EndpointConsumer(
    [Value("${net.primary}")] EndpointOptions primary,
    [Value("${net.endpoints}")] List<EndpointOptions> endpoints,
    [Value("${net.named}")] IReadOnlyDictionary<string, EndpointOptions> named)
{
    // ...
}

public sealed class EndpointOptions
{
    public string? Host { get; set; }
    public int Port { get; set; }
    public bool Secure { get; set; }
}
```

```jsonc
{
  "net": {
    "primary": { "host": "api.example.com", "port": 8443, "secure": true },

    // 实体集合：JSON 数组（推荐）或按下标对象都可以
    "endpoints": [
      { "host": "a.example.com", "port": 8080 },
      { "host": "b.example.com", "port": 9090 }
    ],

    "named": {
      "east": { "host": "east.example.com", "port": 7001 },
      "west": { "host": "west.example.com", "port": 7002 }
    }
  }
}
```

支持的集合/字典形态：

| 声明 | 逗号文本 | 节绑定 |
|---|---|---|
| `T[]` / `List<T>` | ✅ | ✅ |
| `IList<T>` / `ICollection<T>` / `IEnumerable<T>` | ✅ | ✅ |
| `IReadOnlyList<T>` / `IReadOnlyCollection<T>` | ✅ | ✅ |
| `Dictionary<string,V>` / `IDictionary<string,V>` / `IReadOnlyDictionary<string,V>` | ❌ | ✅ |

约定：

- 集合统一返回 `List<T>`（同时满足上面所有列表接口）。
- **字典键必须是 `string`**：`Dictionary<int, T>` 会绑定失败并说明原因。
- 绑定**整体成功或整体失败**，不返回半绑定实例。
- 失败时沿用 `DefaultValue` → `IgnoreUnresolvablePlaceholders` → 抛异常 三级语义。

### 6.4 失败策略与环境变量

```csharp
[Value("${app.token}")]
public string? Token { get; set; }
```

默认策略：键不存在 → 抛 `InjectionException`（消息含成员名与键）。两种放宽方式：

```csharp
// ① 缺省值：键取不到时用它
[Value("${app.token}", DefaultValue = "anonymous")]
public string? Token { get; set; }

// ② 静默忽略：键取不到时注入 null / 默认值，不报错
[Value("${app.token}", IgnoreUnresolvablePlaceholders = true)]
public string? Token { get; set; }
```

环境变量策略：

```csharp
[Value("${app.env}", EnvironmentVariableMode = EnvironmentVariableMode.Override)]
public string? Mode { get; set; }
```

| `EnvironmentVariableMode` | 行为 |
|---|---|
| `Never` | 只读配置源，忽略环境变量 |
| `Fallback`（默认） | 配置源优先，取不到再读环境变量 |
| `Override` | 环境变量优先 |

环境变量名的两种写法都支持：原名直查、`app.name → APP_NAME` 标准转换。

---

## 7. `[ConfigurationProperties]` 强类型绑定

比 `[Value]` 更适合「一整个配置节」：

```csharp
[ConfigurationProperties("storage")]
public sealed class StorageOptions
{
    public string? Root { get; set; }
    public RetryOptions? Retry { get; set; }
    public List<string>? Hosts { get; set; }

    public sealed class RetryOptions
    {
        public int Count { get; set; }
        public int DelayMs { get; set; }
    }
}
```

```csharp
[Component]
public sealed class FileStore(StorageOptions options) { /* 直接注入，无需 [Value] */ }
```

- 标了本注解的类型**不需要** `[Component]`，绑定流程会直接注册为单例。
- 键匹配**大小写不敏感**，层级分隔符 `:` / `.` / `__` 等价。
- **连字符与下划线也互认**（对齐 Spring relaxed binding）：配置写
  `retry-count` / `retryCount` / `RETRY_COUNT`，都能绑定到属性 `RetryCount`。
  - 精确写法优先：同时存在 `retry-count` 与 `retryCount` 时各命中自己。
  - `:` 是层级分隔，`app.name` 与 `appname` 仍是两个键。
  - 归一化落在配置视图层，因此 `[Value]` 占位符同样受益：
    `[Value("${storage.retryCount}")]` 能读到配置里的 `storage:retry-count`。
  - **环境变量层例外**：只能靠标准转换（`app.retryCount` → `APP_RETRYCOUNT`），
    不忽略连字符——与 Spring 的环境变量行为一致。
- 缺失的属性保留默认值（宽松绑定）；**有任何转换失败即整体失败**。

选项：

```csharp
[ConfigurationProperties("storage",
    ValidateOnStart = false,        // 绑定失败只记警告，返回成员为默认值的空实例
    IgnoreUnknownFields = false)]   // 严格模式：配置里多出的键报错
public sealed class StorageOptions { }
```

`ValidateOnStart = false` 是**唯一**允许「带着坏配置启动」的开关，默认关闭。

**构造器绑定**：

```csharp
[ConfigurationProperties("db")]
[ConstructorBinding]
public sealed class DbOptions(string host, int port)
{
    public string Host { get; } = host;
    public int Port { get; } = port;
}
```

显式列出（不必在扫描范围内）：

```csharp
[Configuration]
[EnableConfigurationProperties(typeof(StorageOptions), typeof(CacheOptions))]
public sealed class AppConfiguration { }
```

或按命名空间扫描：

```csharp
[Configuration]
[ConfigurationPropertiesScan("MyApp.Options")]
public sealed class AppConfiguration { }
```

---

## 8. 配置源

### 8.1 三种来源

| 来源 | 需要什么 | 用法 |
|---|---|---|
| 内存字典 | 门面 | `new InMemoryConfigurationView(dict)` |
| `.env` 文件 | 门面（零依赖） | `DotEnvConfigurationView.Load(path)`；或经 Host 接入 `IConfigurationBuilder`：`builder.AddDotEnv(path)` |
| `IConfiguration`（`appsettings.json` / 环境变量 / 命令行 / 内嵌资源……） | 配置包由应用自己引用并构建；**`Sevencat.SharpBoot.Host`** 只负责桥接 | `configuration.AsSharpBootView()` |

`Sevencat.SharpBoot.Host` 只依赖 `Microsoft.Extensions.Configuration.Abstractions` 与
`Microsoft.Extensions.DependencyInjection.Abstractions`：它**不读** JSON、环境变量或命令行——
这些配置源由你在应用里用 `Microsoft.Extensions.Configuration.*` 自己构建成 `IConfiguration` 再传进来。

### 8.2 用 Microsoft.Extensions.Configuration

在应用里（而不是 SharpBoot 里）引用需要的配置包：

```bash
dotnet add package Microsoft.Extensions.Configuration.Json
dotnet add package Microsoft.Extensions.Configuration.EnvironmentVariables
dotnet add package Microsoft.Extensions.Configuration.CommandLine
```

自己构建 `IConfiguration`，再交给宿主包的 `AsSharpBootView()` 包装（命名空间
`SharpBoot.Configuration.Microsoft`）：

```csharp
using Microsoft.Extensions.Configuration;
using SharpBoot.Configuration.Microsoft;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .AddDotEnv(Path.Combine(AppContext.BaseDirectory, ".env"))   // 可选：把 .env 也接进同一个 IConfiguration
    .Build();

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .UseConfiguration(configuration.AsSharpBootView())   // 包装成 IConfigurationView
    .Build();
```

`new MicrosoftConfigurationView(configuration)` 与 `configuration.AsSharpBootView()` 等价。
宿主包**不提供** `LoadFile` / `FromEnvironment` / `FromCommandLine` 这类工厂：
配置怎么来由你决定，它只认一个 `IConfiguration`。

### 8.3 叠加多个来源

用 `CompositeConfigurationView` + `ConfigurationSourceEntry`：按 `Order` 升序，**后者覆盖前者**。

```csharp
var config = new CompositeConfigurationView(
[
    new ConfigurationSourceEntry("appsettings.json", 0, configuration.AsSharpBootView()),
    new ConfigurationSourceEntry(".env", 1, DotEnvConfigurationView.Load(".env")!),
]);

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .UseConfiguration(config)
    .Build();
```

`config.FindProvider("app.name")` 可以查出某个键最终由哪个来源提供，便于排障。

> 如果所有来源都已经放进同一个 `IConfiguration`（比如用 `AddJsonFile` + `AddDotEnv` 链式构建），
> 一个 `configuration.AsSharpBootView()` 就够，不需要再套 `CompositeConfigurationView`。

### 8.4 `.env`

```env
# .env
APP_NAME=booking
APP_PORT=8080
API_BASE=https://api.example.com
FULL_URL=${API_BASE}/v1
export MODE=prod
QUOTED="say \"hi\""
```

```csharp
// 方式一：直接用门面里的视图（零依赖）
var env = DotEnvConfigurationView.Load(Path.Combine(AppContext.BaseDirectory, ".env"));

// 方式二：接入 IConfiguration（需要 Sevencat.SharpBoot.Host）
var configuration = new ConfigurationBuilder()
    .AddDotEnv(Path.Combine(AppContext.BaseDirectory, ".env"))   // optional 默认 true
    .Build();
```

- 支持：`KEY=VALUE`、整行/行尾注释、`export` 前缀、单/双引号、双引号内 `\n \t \" \\`、
  值中 `${NAME}` 引用同文件先前键。
- `APP_NAME=booking` 能被 `${app.name}` 命中（同样的标准转换）。
- 文件不存在时 `DotEnvConfigurationView.Load` 返回 `null`；`AddDotEnv` 默认忽略，
  传 `optional: false` 则抛 `FileNotFoundException`。
- 经 `AddDotEnv` 接入 `IConfiguration` 时，键里的 `_`、`.`、`__` 都折叠成层级分隔符：
  `APP_NAME` 等价于 `app:name`，因此 `configuration["app:name"]`、`GetSection("app")["name"]`
  与 `${app.name}` 都能命中；`APP_RETRY_COUNT` 这类名字在宽松匹配下也能绑定到 `RetryCount`。
- `.env` 只在构建时读一次，不监听文件变化，也不支持 `Reload`。

### 8.5 自定义配置源

实现 `IConfigurationView` 两个成员即可，任何数据源都能接：

```csharp
public sealed class DbConfigurationView : IConfigurationView
{
    // 键统一用冒号分层，与框架内部表示一致（appsettings / 环境变量都归一化成这样）。
    private readonly Dictionary<string, string> _rows = LoadFromDatabase();

    public string? GetValue(string key)
        => _rows.TryGetValue(key, out var value) ? value : null;

    public IReadOnlyList<string> GetChildKeys(string key)
    {
        var prefix = key.Length == 0 ? string.Empty : key + ":";
        return [.. _rows.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..].Split(':')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
```

> `GetChildKeys` 决定强类型绑定与 `[Value]` 集合绑定能否枚举到子节点；
> 只用标量时返回空数组也能工作。


---

## 9. 生命周期

| 生命周期 | 行为 |
|---|---|
| `Singleton`（默认） | 容器内唯一；**构建完成后立即创建**（eager） |
| `Prototype` | 每次解析新实例；销毁由容器托管 |
| `Scoped` | 每个 `IServiceScope` 内唯一 |

```csharp
[Component]                                   // 默认 Singleton + eager
public sealed class Cache { }

[Component]
[Lazy]                                        // Singleton，但不在启动时创建
public sealed class ExpensiveService { }

[Component]
[Scope(BeanLifetime.Prototype)]               // 每次解析新实例
public sealed class RequestContext { }

[Component]
[Scope(BeanLifetime.Scoped)]                  // 每个作用域一个
public sealed class DbSession { }
```

### 9.1 初始化与销毁回调

```csharp
[Component(InitMethod = nameof(Start), DestroyMethod = nameof(Stop))]
public sealed class Worker
{
    [PostConstruct]
    public void AfterInjection() { }          // 注入完成后立即调用

    public void Start() { }                   // 在 [PostConstruct] 之后

    [PreDestroy]
    public void BeforeShutdown() { }          // 容器释放前

    public void Stop() { }                    // 在 [PreDestroy] 之后
}
```

完整顺序（多组件、多后置处理器的实测结果见 [§2](#2-di-全流程与执行顺序)）：

```
构造 → 注入 → 所有 后置处理器.Before → [PostConstruct] → InitMethod
     → 所有 后置处理器.After → 就绪
释放时：[PreDestroy] → DestroyMethod → Dispose
```

- 生命周期方法必须**无参**；允许返回 `void` / `Task` / `ValueTask`，引擎同步等待。
- 一个类只允许一个 `[PostConstruct]` 与一个 `[PreDestroy]`。
- 销毁回调**逆序**执行（后创建的先销毁），单个失败只记诊断、不中断其它释放。
- `[Lazy]` 与 `[PostConstruct]` 组合时，回调在**首次解析时**执行，不是启动时。

**销毁回调在哪个生命周期生效**（已实测）：

| 生命周期 | 时机 | 是否执行 `[PreDestroy]` / `DestroyMethod` | 是否释放 `IDisposable` |
|---|---|---|---|
| `Singleton` | `app.Dispose()` | ✅ 逆序 | ✅ 在注解回调之后 |
| `Scoped` | `scope.Dispose()` | ✅ | ✅ 在注解回调之后 |
| `Prototype` | — | ❌ | ❌ 由调用方自行负责（与 Spring 一致） |

---

## 10. 作用域与容器自注入

### 10.1 创建作用域

```csharp
using var scope = app.Container.CreateScope();
var session = scope.Services.Resolve<DbSession>();   // 该作用域内唯一
```

同一作用域内多次解析得到同一实例；跨作用域不同。作用域释放时回收它托管的可释放对象。

### 10.2 注入容器自身

`IContainer` 与 `IServiceScope` 都可以直接注入，用于在 Bean 内部动态解析：

```csharp
[Component]
public sealed class DynamicResolver(IContainer container)
{
    public T Resolve<T>() where T : notnull => container.Resolve<T>();
}
```

```csharp
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class ScopedResolver(IServiceScope scope)
{
    // scope.Services 就是「当前作用域」的视图
    public DbSession Session => scope.Services.Resolve<DbSession>();
}
```

- 注入到的是**当前作用域的视图**：`Scoped` 组件拿到自己所在作用域，`Singleton` 拿到根容器。
- `IServiceScope` 是**不拥有**作用域的包装：`Dispose` 它不会拆掉真实作用域。
  需要新作用域时用 `container.CreateScope()`。
- 应用层 `app.Container.Resolve<IContainer>()` 同样可用。

### 10.3 Scoped 与根容器

**根容器本身就是一个作用域**，与 Spring 的容器语义一致。因此从根容器解析 Scoped 得到的是
「应用生命周期内唯一」的实例：

```csharp
var a = app.Container.Resolve<DbSession>();
var b = app.Container.Resolve<DbSession>();
Assert.Same(a, b);                        // ✓ 根作用域内唯一

using var scope = app.Container.CreateScope();
var c = scope.Services.Resolve<DbSession>();
Assert.NotSame(a, c);                     // ✓ 子作用域各有一份
```

**推论：单例可以依赖 Scoped**，拿到的是根作用域里的那一份（生命周期被延长到应用结束）：

```csharp
[Component]                                   // 单例
public sealed class Service(ScopedThing scoped)  // 可用，但 scoped 实际是应用级单例
```

这是刻意的取舍：它让「宿主注册的框架服务（大量依赖 `IOptions`/`ILogger` 等 Scoped 或单例服务）」
能够正常工作，代价是失去了「单例误捕获 Scoped」的编译期/启动期保护。
确实需要「每次请求一份」时，仍应通过 `IContainer` 显式开作用域：

```csharp
[Component]
public sealed class Good(IContainer container)
{
    public void DoWork()
    {
        using var scope = container.CreateScope();
        var session = scope.Services.Resolve<DbSession>();
    }
}
```

**作用域可以嵌套**：`scope.Services.CreateScope()` 得到的是子作用域，与外层各持一份 Scoped
实例，释放内层不会连带释放外层。

**Scoped 的释放时机**：作用域释放时，先执行 `[PreDestroy]` → `DestroyMethod`，再调用
`IDisposable.Dispose()`；同一个作用域内按「后创建先释放」的顺序执行。根作用域的那一份随
容器一起释放（在单例销毁之后）。

释放队列由容器自己维护（`ScopeState`），因此**根容器不需要任何特判**——它本来就是作用域，
释放逻辑与子作用域完全一致。单例的注解回调由引擎的 `Shutdown` 统一执行，早于容器释放。

---

## 11. `[Order]` 与 `[DependsOn]`

### 11.1 `[Order]` 决定创建顺序

`[Order]` 值**小者先创建**，同时影响集合注入的元素顺序与 AOP 通知链的嵌套层次。

```csharp
[Component]
[Order(0)]
public sealed class First { }        // 最先

[Component]
[Order(10)]
public sealed class Second { }

[Component]
public sealed class Unordered { }    // 未标注 = 0，与 First 同级，按元数据标记排
```

实测创建顺序：

```
Unordered(0) → First(0) → Second(10)
```

排序键依次为：`Order` → 程序集名 → `MetadataToken`。因此未标 `[Order]` 的组件
保持**源码声明顺序**（同一程序集内）。

> 注意：`[Order]` 只决定**尝试顺序**。实际创建顺序还受依赖约束——被依赖者一定先创建，
> 即使它的 `[Order]` 更大。实测：

```csharp
[Component][Order(1)]
public sealed class SmallOrderDependsOnBig(BigOrder big) { }

[Component][Order(99)]
public sealed class BigOrder { }
```

```
实际顺序：BigOrder(99) → SmallOrderDependsOnBig(1)
```

### 11.2 `[DependsOn]` 声明「必须先就绪」

```csharp
[Component]
[DependsOn(typeof(DatabaseMigrator))]         // 按类型
[DependsOn("cacheWarmer")]                    // 按名称
public sealed class ApiServer { }
```

- 只影响**实例化顺序**，不注入任何成员。
- 依赖缺失**不会**导致启动失败，只记一条警告（`SB1018`）。

### 11.3 两者怎么选

| 场景 | 用哪个 |
|---|---|
| 「这两个组件谁先建」但不关心依赖注入 | `[Order]` |
| 「B 必须等 A 完全就绪（含 `[PostConstruct]`）」 | `[DependsOn]` |
| B 真的需要 A 的实例 | 构造器注入（最推荐） |

---

## 12. `[Primary]` 与多候选

同一接口有多个实现时，按类型解析会**报歧义**（不会静默取某一个）：

```csharp
[Service("alipay")] public sealed class AlipayGateway : IPaymentGateway { }
[Service("wechat")] public sealed class WechatGateway : IPaymentGateway { }

[Component]
public sealed class Broken(IPaymentGateway gateway) { }   // ✗ 2 个候选，且没有 [Primary]
```

三种解决方式：

```csharp
// ① 指定 [Primary]
[Service("alipay")] [Primary] public sealed class AlipayGateway : IPaymentGateway { }

// ② 按名注入
[Component]
public sealed class Ok1([Qualifier("wechat")] IPaymentGateway gateway) { }

// ③ 接受全部实现
[Component]
public sealed class Ok2(IEnumerable<IPaymentGateway> gateways) { }
```

`Required = false` 时多候选注入 `null` 而不是报错。

> 条件装配里的 `[ConditionalOnSingleCandidate]` 目前只判断**注册数是否为 1**（见 §21）。

---

## 13. 条件装配

条件在**注册阶段**即时求值，不满足则跳过该注册（并记一条 `SB1030` 信息级诊断）。

| 注解 | 成立条件 |
|---|---|
| `[ConditionalOnProperty("k")]` | 键存在 |
| `[ConditionalOnProperty("k", HavingValue = "v")]` | 键等于 `v`（忽略大小写） |
| `[ConditionalOnProperty("k", MatchIfMissing = true)]` | 键不存在时也算成立 |
| `[ConditionalOnBean(typeof(T))]` | 容器中已有 `T` |
| `[ConditionalOnMissingBean(typeof(T))]` | 容器中没有 `T`（提供默认实现时常用） |
| `[ConditionalOnSingleCandidate(typeof(T))]` | `T` 恰好只有 1 个注册 |
| `[ConditionalOnClass("Full.Type.Name")]` | 该类型可加载 |
| `[ConditionalOnMissingClass("Full.Type.Name")]` | 该类型不可加载 |
| `[ConditionalOnExpression("#{...}")]` | 表达式为真（求值失败视为假） |
| `[Profile("prod")]` | 指定 profile 已激活 |

```csharp
[Service]
[ConditionalOnMissingBean(Types = [typeof(IClock)])]
public sealed class DefaultClock : IClock { }

[Service]
[ConditionalOnProperty("features.cache", HavingValue = "true")]
public sealed class RedisCache : ICache { }

[Service]
[ConditionalOnClass(TypeNames = ["StackExchange.Redis.ConnectionMultiplexer"])]
public sealed class RedisCacheProvider { }
```

> **注意属性写法**：`OnBean` / `OnMissingBean` / `OnClass` / `OnMissingClass` 用**属性**指定目标，
> 不是构造参数——`[ConditionalOnMissingBean(Types = [typeof(T)])]`。
> 只有 `[ConditionalOnSingleCandidate(typeof(T))]` 与 `[ConditionalOnProperty("key")]` 是构造参数。

**求值顺序很重要**：`OnBean` / `OnMissingBean` 只看「求值时刻之前」的注册。
需要「B 存在才注册 A」时，让 B 的 `[Order]` 更小。条件也可以用多个，全部满足才注册。

profile 通过构建器声明：

```csharp
new SharpBootBuilder().UseProfiles("prod", "cn");
```

并在配置里也能读到 `${spring.profiles.active}`。

---

## 14. 自动配置

自动配置 = 「按条件批量装配」，用于类库向宿主注入默认实现。

```csharp
[AutoConfiguration]
[ConditionalOnProperty("features.cache", MatchIfMissing = true)]
[AutoConfigureBefore(typeof(MonitoringAutoConfiguration))]
public sealed class CacheAutoConfiguration
{
    [Bean]
    [ConditionalOnMissingBean(typeof(ICache))]
    public ICache Cache() => new InMemoryCache();
}
```

排序规则（依次）：

1. `[AutoConfigureBefore]` / `[AutoConfigureAfter]` 声明的偏序关系
2. `[AutoConfigureOrder]` 的数值
3. 类名与元数据标记（稳定兜底）

清单文件 `SharpBoot.imports`（作为嵌入式资源，每行一个类型全名）：

```text
MyLib.CacheAutoConfiguration
MyLib.LoggingAutoConfiguration
```

读取与排除：

```csharp
var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .ExcludeAutoConfigurations(typeof(CacheAutoConfiguration))   // 按类型
    .ExcludeAutoConfigurations("LoggingAutoConfiguration")       // 按名称
    .Build();
```

---

## 15. AOP

**只支持接口代理**（基于 BCL `DispatchProxy`，不引入 Castle）。切面只能作用于**有接口的服务**，
且必须通过**接口**解析：

```csharp
public interface IOrderService { string Place(string id); }

[Service("orderService")]
public sealed class OrderService : IOrderService
{
    public string Place(string id) => "ok:" + id;
}

[Aspect(Order = 0)]
[Component]
public sealed class LoggingAspect
{
    [Pointcut("execution(* OrderService.*(..))")]     // 切入点
    public void Watch() { }

    [Before]
    public void OnBefore(IAspectInvocation invocation) => Console.WriteLine($"→ {invocation.Method.Name}");

    [Around]
    public async Task<object?> OnAround(IAspectInvocation invocation, Func<Task<object?>> proceed)
    {
        var result = await proceed();
        return result;
    }

    [AfterReturning]
    public void OnReturned(IAspectInvocation invocation) { }

    [AfterThrowing]
    public void OnThrown(Exception ex) { }

    [After]
    public void OnAfter() { }
}
```

通知执行顺序（`docs/decisions.md` §7.2）：

```
around-in → before → 目标方法 → after-returning → after → around-out
异常时：around-in → before → 目标 → after-throwing → after
```

### 15.1 通知方法签名

| 通知 | 可用参数 |
|---|---|
| `[Before]` / `[After]` / `[AfterReturning]` | 无参、`IAspectInvocation` |
| `[Around]` | `(IAspectInvocation, Func<Task<object?>>)` |
| `[AfterThrowing]` | `Exception`、`IAspectInvocation`、两者 |

均允许返回 `void` / `Task` / `ValueTask`。`[Around]` 不调用 `proceed` 即**短路**目标方法。

### 15.2 切入点语法

只能写在切面类的方法上（AspectJ 子集）：

```
execution([modifiers] ret [declaringType.]method(params) [throws T])
within(typePattern)
@annotation(attrType) | @within(attrType) | @target(attrType)
args(typePattern, ...)
bean(namePattern)
true()
```

- 通配：`*` 单段任意字符，`..` 任意参数/任意包层级，`+` 子类型。
- 组合：`&&`、`||`、`!` 与括号（也接受 `and` / `or` / `not`）。
- `@annotation(Audited)` 与 `@annotation(AuditedAttribute)` 等价。

### 15.3 排除切面 `[IgnoreAop]`

```csharp
[IgnoreAop]                                   // 类级：排除全部切面
public sealed class NoAopService : INoAopService { }

[IgnoreAop(Targets = [typeof(LoggingAspect)])]  // 类级：只排除指定切面
public sealed class PartiallyWoven : IService { }

public sealed class MethodLevel : IService
{
    [IgnoreAop]                               // 方法级：只排除该方法
    public void Untraced() { }
}
```

### 15.4 实际织入范围

| 位置 | 织入 |
|---|---|
| 注入（构造器/属性/字段/方法） | ✅ |
| 集合注入的每个元素 | ✅ |
| `app.Container.Resolve` / 子作用域 | ✅ |
| 按实现类型解析（`Resolve<OrderService>()`） | ❌ 不做类代理，记 `SB1002` |
| `Lazy<T>` / `ObjectFactory<T>` 内部 | ❌ 包装器本身不织入 |

关闭 AOP：

```csharp
new SharpBootBuilder().UseProxyFactory(NullProxyFactory.Instance);   // 记 SB1001 并降级
```

**自调用不经过代理**：`this.OtherMethod()` 不触发切面（与 Spring 一致）。

---

## 16. 表达式 `#{}`

自研 SpEL 兼容子集，藏在 `IExpressionEngine` 后面，无第三方依赖。

```csharp
[Value("#{2 + 3}")] public int Sum { get; set; }                     // 5
[Value("#{${app.port} + 1}")] public int NextPort { get; set; }      // 占位符先替换
[Value("#{'${app.name}' + '!'}")] public string? Greeting { get; set; }
[Value("#{{1, 2, 3}.count()}")] public int Count { get; set; }       // 3
[Value("#{@orderService.Name}")] public string? BeanName { get; set; }  // 引用容器 Bean
```

支持：

| 类别 | 语法 |
|---|---|
| 字面量 | 数字、字符串（单引号）、`true`/`false`/`null` |
| 运算符 | `+ - * / %`、`== != < <= > >=`、`&& \|\| !`、三元 `? :` |
| 关系 | `in`、`like`（`% _ * ?` 通配）、`matches`（正则，1 秒超时）、`between`、`is` |
| 成员访问 | 属性/字段链 `a.b.c`（忽略大小写）、索引 `a[0]`、`map['k']` |
| 方法调用 | 反射调用，带重载解析 |
| 内联集合 | 列表 `{1, 2, 3}`、字典 `#{'a': 1}` |
| 集合运算 | 筛选 `.?{cond}`、投影 `.!{expr}`、首个 `.^{cond}`、末个 `.${cond}`，`#this` 指当前元素 |
| 聚合 | `count()`、`sum()`、`max()`、`min()`、`avg()`、`sort()` |
| Bean 引用 | `@beanName` |

`#{}` 与 `${}` 的求值顺序固定：**先 `${}`，再 `#{}`**（`.${cond}` 是集合运算符，必须先吃掉配置占位符）。

安全策略（`ExpressionOptions`，默认保守）：

| 项 | 默认 |
|---|---|
| 允许类型 | Math / Convert / Guid / DateTime / DateTimeOffset / TimeSpan / Decimal / String / StringBuilder |
| `T()` 泛型静态调用 | 拒绝 |
| `new` | 拒绝 |
| 任意静态成员调用 | 拒绝 |
| 最大长度 / 深度 | 有限制 |

需要放宽时显式传入自定义 `ExpressionOptions`：

```csharp
new SharpBootBuilder().UseExpressions(new DefaultExpressionEngine(myOptions));
```

---

## 17. 模块与动态注册

模块适合把「一组注册」集中到一个类，且不需要程序集扫描：

```csharp
public sealed class MyModule : IocModule
{
    public override void Configure(IRegistrationContext context)
    {
        context.Add(new BeanRegistration
        {
            ImplementationType = typeof(LegacyService),
            Services = [ServiceKey.Of<ILegacyService>()],
            Lifetime = BeanLifetime.Singleton,
        });

        context.AddInstance(existingInstance, ServiceKey.Of<IConfigMarker>());  // 登记现成实例
    }
}
```

```csharp
new SharpBootBuilder()
    .AddModule(new MyModule())
    .Build();
```

模块在**阶段一 A** 执行，因此后续组件的条件装配能看到模块登记的注册。

> 通过模块登记、且没有 `Descriptor` 的类型退化为「按构造器创建 + 构造参数按类型解析」，
> **不做属性/字段注入与生命周期回调**。需要完整能力请用 `[Component]` 扫描。

动态注册也可以是工厂：

```csharp
context.Add(new BeanRegistration
{
    ImplementationType = typeof(IClock),
    Services = [ServiceKey.Of<IClock>("utc")],
    Factory = _ => new SystemClock(TimeZoneInfo.Utc),   // 完全自己控制实例
});
```

---

## 18. 启动钩子与 Bean 后置处理器

### 18.1 `IOrderedStartable`：整个应用执行一次

```csharp
[Component]
public sealed class WarmupTask : IOrderedStartable
{
    public int Index => 10;          // 值小者先执行

    public void Start() { /* 预热缓存、校验配置、启动后台任务 */ }
}
```

在**所有单例预实例化之后**执行，按 `Index` 升序、再按类型全名排序。

### 18.2 `IBeanPostProcessor`：作用于每个 Bean

```csharp
[Component]
public sealed class AuditProcessor : IBeanPostProcessor
{
    public object? BeforeInitialization(object instance, ServiceKey serviceKey) => null;  // 不替换

    public object? AfterInitialization(object instance, ServiceKey serviceKey)
        => instance is IAuditable auditable ? Wrap(auditable) : null;
}
```

- 返回 `null` 表示不替换；返回其它实例则替换。
- 后置处理器**不会处理自己**（避免递归）。
- 位置：注入之后、`[PostConstruct]` 之前/之后。

---

## 19. 宿主集成（Generic Host / ASP.NET Core）

`SharpBootContainerBuilder` 既是 `IServiceProviderFactory`，也是引擎配置入口。
两种宿主的接法相同，只是入口 API 不同。

### 19.1 Generic Host（控制台 / Worker Service）

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharpBoot.Host;

var host = Host.CreateDefaultBuilder(args)
    .UseServiceProviderFactory(
        new SharpBootContainerBuilder()     // 未指定后端时用内置实现
            .Configure(engine => engine.ScanAssemblies(typeof(Program).Assembly)))
    .ConfigureServices(services =>
    {
        services.AddHostedService<MyWorker>();      // 由宿主驱动启停
        services.AddScoped<MyDbContext>();
    })
    .Build();

await host.RunAsync();      // 内部已处理 StartAsync / StopAsync / Dispose
```

`IHostedService` 的 `StartAsync` / `StopAsync` 由宿主驱动，且**可以从容器取依赖**
（包括 `[Component]` 扫描来的组件）：

```csharp
public sealed class MyWorker : BackgroundService
{
    private readonly IHostedDependency _dependency;   // 来自 SharpBoot 扫描

    public MyWorker(IHostedDependency dependency) => _dependency = dependency;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        => await Task.Delay(Timeout.Infinite, stoppingToken);
}
```

**框架服务可直接解析**：`IConfiguration`、`IHostEnvironment`、`ILoggerFactory`、
`IHostApplicationLifetime`、`IServiceScopeFactory` 等都能从 `host.Services` 取到。

**关闭顺序**（实测）：

```
host.StopAsync()
  → ApplicationStopping → 各 IHostedService.StopAsync → ApplicationStopped
host.Dispose()
  → 单例逆序执行 [PreDestroy] → DestroyMethod → 容器释放 IDisposable
```

`StopAsync` 的取消令牌由宿主透传；单例销毁**只执行一次**（`StopAsync` 与 `Dispose` 都触发关闭流程时不会重复）。

### 19.2 MS.DI 注册的映射

| `ServiceDescriptor` | SharpBoot |
|---|---|
| `AddSingleton` | `Singleton` |
| `AddScoped` | `Scoped`（每请求一个） |
| `AddTransient` | `Prototype` |
| `AddSingleton(instance)` | 工厂返回该实例 |
| `AddSingleton(sp => ...)` | 工厂接收当前作用域的 `IServiceProvider` |
| `AddSingleton<T>()`（实现类型） | 由 `ActivatorUtilities.CreateInstance` 构造 |

**注意**：DI 注册的类型**没有扫描元数据**，因此属性/字段注入、`[PostConstruct]`、AOP
对它们**不生效**，只有构造器注入可用。需要这些能力请用 `[Component]` 扫描。

> 实现类型之所以交给 `ActivatorUtilities` 而不是本框架的激活器：框架服务普遍有多个构造器重载
> 与可选依赖（`LoggerFactory`、`OptionsFactory<>` 等），`ActivatorUtilities` 是它们的既定前提。
> 自研构造会让宿主启动直接失败——这条是真实宿主测出来的，见 decisions §1.3。

### 19.3 解析语义（对齐 MS.DI）

- 未注册 → `null`；`GetRequiredService` 抛 `InvalidOperationException`。
- `IEnumerable<T>` 零注册 → **空集合**。
- 同类型多注册 → `GetService<T>()` 返回**最后一个**，`IEnumerable<T>` 返回全部。
- 实现了 `IServiceProviderIsService`、`ISupportRequiredService`、`IKeyedServiceProvider`。
- 带键注册（`AddKeyedSingleton`）要求键是 **字符串**，否则构建期报错。
- 带键注册使用实现类型时，构造函数里的 `[ServiceKey]` 参数由注册键提供
  （`AddKeyedSingleton<Foo>("a")` + `Foo([ServiceKey] string name)` → `name == "a"`）。

### 19.4 每请求一个组件

```csharp
services.AddScoped<MyDbContext>();
```

```
AddScoped<T>() → ServiceLifetime.Scoped → BeanLifetime.Scoped
               → 每个请求由 IServiceScopeFactory 建 IServiceScope
               → HttpContext.RequestServices 即该作用域
```

不要把它注入到单例里：单例会拿到**根作用域**的那一份，生命周期被延长到整个应用。
需要每请求一份时注入 `IContainer`（或 `IServiceScopeFactory`）按需开作用域（见 §10.3）。

### 19.5 把存量 `IServiceCollection` 导入 SharpBoot

**Web / Generic Host** 不需要这一步：直接把 `SharpBootContainerBuilder` 交给
`UseServiceProviderFactory`，宿主会把自己的服务集合交进来（见 §19.1）。

**控制台 / 库 / 测试**里已有 `IServiceCollection` 注册时，用扩充方法并入：

```csharp
using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Host;

var services = new ServiceCollection();
services.AddSingleton<ILegacyClock, LegacyClock>();
services.AddScoped<LegacyUnitOfWork>();
services.AddSingleton<Func<ILegacyClock>>(sp => () => sp.GetRequiredService<ILegacyClock>());

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)      // 可以没有：导入本身就够
    .ImportServiceCollection(services)              // 旧注册并入
    .Build();

var clock = app.Resolve<ILegacyClock>();           // 旧服务照常可用
```

行为说明：

- **生命周期保持**：`Singleton` / `Scoped` / `Transient` 分别映射到
  `Singleton` / `Scoped` / `Prototype`（已验证同作用域共享、跨作用域不同）。
- **实例注册**返回同一对象；**工厂注册**拿到的是当前作用域的 `IServiceProvider`。
- 导入发生在「阶段一 A」，因此后续注解组件的条件装配能看到它们
  （`[ConditionalOnBean(typeof(ILegacyClock))]` 会成立）。
- 只导入、不扫描也能构建（内部自动放开「必须指定扫描范围」的检查）。

**能力差异（重要）**：导入的注册**没有扫描元数据**，所以只有构造器注入生效——
属性/字段注入、`[PostConstruct]`、AOP 织入都不适用。需要这些能力时把类型改成 `[Component]` 扫描。

> 该扩充方法在 `Sevencat.SharpBoot.Host` 里。纯控制台项目若不想引 Host 包，
> 也可以手写一个 `IocModule` 把需要的几条注册 `context.Add(...)` 进去（见 §17）。

### 19.6 包边界与 MS.DI 语义差异

**包边界**（只有两个包）：

| 场景 | 需要引用 |
|---|---|
| 控制台 / 类库 / 测试 / 只需要 `.env` | `Sevencat.SharpBoot` |
| 要读 `appsettings.json`、环境变量、命令行、内嵌资源 | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Host`（+ 应用自己的 `Microsoft.Extensions.Configuration.*` 配置包） |
| Generic Host / ASP.NET Core | 同上（Host 包同时提供 `IServiceProviderFactory` 桥接） |

- 门面**零 NuGet 依赖**：注解、引擎、内置容器后端、配置抽象与 `.env` 解析都在里面，
  控制台只引一个包就能完整运行。
- 门面不引 `Microsoft.Extensions.DependencyInjection`：宿主桥接在 `SharpBoot.Host`，
  不用 Generic Host 的项目不会被拖入 DI 生态。
- `SharpBoot.Host` **只依赖 `Microsoft.Extensions.Configuration.Abstractions` 与
  `Microsoft.Extensions.DependencyInjection.Abstractions`**：不引用具体的配置源包
  （`.Json` / `.EnvironmentVariables` / `.CommandLine`）。`IConfiguration` 由用户自己构建后传入。
- `SharpBoot.Host` 由 `PublicApiTests` 守住「公开面只有 `SharpBoot.*` 类型」与「只依赖抽象包」。

**与 Microsoft.Extensions.DependencyInjection 的语义差异**：

| 主题 | MS.DI | SharpBoot |
|---|---|---|
| `[Component]` 扫描类型 | 没有此概念 | 构造器 + 属性/字段/方法注入、`[PostConstruct]`、AOP 都生效 |
| `AddScoped<T>()` 等 DI 注册 | 完整 | 只有构造器注入；属性注入、`[PostConstruct]`、AOP 不生效 |
| 集合注入 | `IEnumerable<T>` / `IList<T>` 等都可用 | 只支持 `IEnumerable<T>`（字典映射另算，见 §5.5） |
| 循环依赖 | 不支持 | 不支持；构造器环与属性环都抛 `CircularDependencyException`（含链路） |
| 从根解析 Scoped | 开发环境 `ValidateScopes` 下抛 `InvalidOperationException` | 根容器就是作用域，返回应用级唯一实例 |
| 同类型多注册 | `GetService<T>()` 取最后一个 | 相同（`IEnumerable<T>` 按注册顺序全收） |
| 未注册 | `GetService` 返回 `null`，`GetRequiredService` 抛异常 | 相同 |
| Keyed Service | 任意 `object` 键 | 只支持 `string` 键，否则构建期报错 |

**关闭顺序**（宿主）：`StopAsync` 只停 `IHostedService`；容器与单例销毁发生在 `Dispose`：

```
host.StopAsync()   → ApplicationStopping → 各 IHostedService.StopAsync → ApplicationStopped
host.Dispose()     → 单例逆序 [PreDestroy] → DestroyMethod → 容器释放 IDisposable
```

完整可运行示例：`sample/ConsoleHost`（Builder + 配置 + 报告）与
`sample/WebHost`（`UseServiceProviderFactory` + 每请求作用域）。

---

## 20. 诊断、日志与装配报告

```csharp
var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .UseLogger(myLogger)             // ISharpBootLogger
    .UseDiagnostics(myDiagnostics)   // ISharpBootDiagnostics
    .CollectReport()                 // 收集完整装配报告
    .Build();

foreach (var d in app.Diagnostics)
    Console.WriteLine($"{d.Level} {d.Code}: {d.Message}");

Console.WriteLine(app.Report?.ToString());     // 注册表 + 条件跳过原因
Console.WriteLine(app.RegisteredBeanNames.Count);
```

常见诊断码：

| 码 | 含义 |
|---|---|
| `SB1001` | 运行时不支持动态代码，AOP 降级 |
| `SB1002` | 目标类型没有可代理接口 |
| `SB1010` | Bean 名称重复 |
| `SB1011` / `SB1012` | `[Autowired]` 构造器多个 / 构造器选择不唯一 |
| `SB1013` | 注入目标不可写 |
| `SB1014` | 没有公开构造器 |
| `SB1016` / `SB1017` | 生命周期方法签名非法 / 回调抛异常 |
| `SB1018` | `[DependsOn]` 依赖缺失 |
| `SB1019` | 单例预实例化失败 |
| `SB1030` | 条件不满足，注册被跳过 |
| `SB1042` | 配置绑定失败 |
| `SB1070` | 开放泛型在后端能力上有降级 |

自定义日志器只需实现 `ISharpBootLogger`；默认是 `NullSharpBootLogger`（不输出）。

---

## 21. 已知限制

这些是刻意设计或当前未做的，避免踩坑。详细理由见 [decisions.md](decisions.md)。

| 限制 | 现状 |
|---|---|
| 循环依赖 | 构造器环与属性环**都直接报错**（`CircularDependencyException`，含完整链路）。`Lazy<T>` / `ObjectFactory<T>` **不能**打破构造器环 |
| 集合注入 | 注入点只支持 `IEnumerable<T>`；`List<T>` / `IList<T>` / `T[]` 不可用（`[Value]` 的集合绑定是另一码事）。字典映射 `IReadOnlyDictionary<string,T>` **支持** |
| 类代理 | 不支持。切面只能作用于有接口的服务，且需通过接口解析 |
| 开放泛型 | 只做构造器注入，属性注入与 AOP 不生效（`SB1070`）。支持**按闭合形态注入**（`IRepository<>` 注册 → `IRepository<Foo>` 可注入） |
| Scoped | 根容器本身是一个作用域：从根容器解析得到「应用级唯一」实例；单例可以依赖 Scoped（会被延长到应用结束） |
| 容器自身 | `IContainer` / `IServiceScope` 可注入，但 `IEnumerable<IContainer>` 无意义（不扩展集合语义） |
| NativeAOT / 裁剪 | 不支持（扫描与反射装配跟裁剪本质对立） |
| `[Configuration]` 子类增强 | 不支持。配置类内直接调用自身 `[Bean]` 方法会得到新实例 |
| `[ConditionalOnSingleCandidate]` | 只判断注册数是否为 1，**不**考虑 `[Primary]` |
| 环境变量键 | 只做标准转换（`app.name` → `APP_NAME`），不做连字符宽松匹配（无法枚举环境变量） |
| 第三方容器 | 不支持。内置后端是唯一实现；`IContainerBackend` 仍对外开放，可自行接入 |
| DI 注册的类型 | 只有构造器注入；没有属性注入、`[PostConstruct]`、AOP |
| 原型 | 不执行 `[PreDestroy]` / `DestroyMethod`；容器也不跟踪其 `IDisposable`（与 Spring 相同） |
| 单例依赖 Scoped | Scoped 会被延长到应用结束，等同于应用级单例 |
