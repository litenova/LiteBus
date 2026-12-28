using System;

namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     Module that owns child modules as part of its configuration.
/// </summary>
/// <remarks>
///     The registry expands children during registration and adds explicit ordering edges before topological
///     sorting.
/// </remarks>
/// <example>
///     Declare a child module from the parent module:
///     <code>
///         public void DeclareChildren(Action&lt;IModule&gt; registerChild)
///         {
///             registerChild(new OrderNotificationModule());
///         }
///     </code>
/// </example>
public interface ICompositeModule : IModule
{
    /// <summary>
    ///     Order in which the parent and its children build.
    /// </summary>
    /// <value><see cref="CompositeModuleBuildOrder.ParentFirst" /> by default.</value>
    CompositeModuleBuildOrder BuildOrder => CompositeModuleBuildOrder.ParentFirst;

    /// <summary>
    ///     Declares child modules by invoking <paramref name="registerChild" /> for each one.
    /// </summary>
    /// <param name="registerChild">Called once per child module to register it with the module registry.</param>
    /// <remarks>
    ///     The registry calls this method during <see cref="IModuleRegistry.Register" /> before any
    ///     <see cref="IModule.Build" /> call. The builder action runs inside this method so every child is known
    ///     before the graph is frozen.
    /// </remarks>
    void DeclareChildren(Action<IModule> registerChild);
}
