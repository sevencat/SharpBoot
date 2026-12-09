namespace SharpBoot.Attributes;

/// <summary>
/// 声明附加配置源。多个来源按 <see cref="Order"/> 升序叠加，后者覆盖前者。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class PropertySourceAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="path">文件路径、内嵌资源名，或自定义 <c>IConfigurationProvider</c> 的标识。</param>
    public PropertySourceAttribute(string path)
    {
        Path = path;
    }

    /// <summary>配置源标识。</summary>
    public string Path { get; }

    /// <summary>
    /// 叠加顺序，值小者先加载（优先级低）。
    /// </summary>
    /// <remarks>
    /// 为 <see langword="null"/> 时不参与排序，按源码声明顺序排列——这样「后声明的覆盖先声明的」
    /// 符合直觉，也不需要用户为每个来源都填数字。
    /// </remarks>
    public int? Order { get; set; }

    /// <summary>为 <see langword="true"/> 时，来源缺失不报错。</summary>
    public bool Optional { get; set; }

    /// <summary>
    /// 是否监听文件变化并重新加载。只对文件源有效；内嵌资源与自定义源恒为不重载。
    /// </summary>
    public bool ReloadOnChange { get; set; }

    /// <summary>是否为内嵌资源（程序集资源）而非磁盘文件。</summary>
    public bool Embedded { get; set; }
}
