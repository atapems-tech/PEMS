using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions
{
    /// <summary>
    /// SCRUM-1318 (W0-1): the home of the named functions. A function written in a module folder of the home is registered by the engines' one generic scan, without a line of
    /// its own in Program.cs or in a registration file.
    /// </summary>
    public class NamedFunctionHomeTests
    {
        private const string Home = "PEMS.Tests.Definitions.FunctionHome";

        [Fact]
        public void The_scan_finds_every_concrete_function_in_the_home_and_below_it_in_the_order_of_their_names()
        {
            var found = EngineRegistrations.ModuleFunctionTypes(typeof(NamedFunctionHomeTests).Assembly, Home);

            Assert.Equal(new[] { typeof(FunctionHome.Shop.CloseOrder), typeof(FunctionHome.Shop.Returns.Reopen) }, found);
        }

        [Fact]
        public void The_scan_leaves_out_abstract_classes_other_types_and_other_namespaces()
        {
            var found = EngineRegistrations.ModuleFunctionTypes(typeof(NamedFunctionHomeTests).Assembly, Home);

            Assert.DoesNotContain(typeof(FunctionHome.Shop.FunctionBase), found);
            Assert.DoesNotContain(typeof(FunctionHome.Shop.NotAFunction), found);
            Assert.DoesNotContain(typeof(FunctionHomeElsewhere.Stray), found);
        }

        [Fact]
        public void The_engines_register_each_function_of_the_home_once_and_scoped()
        {
            var services = new ServiceCollection();
            EngineRegistrations.AddModelEngines(services);
            var registered = services.Where(d => d.ServiceType == typeof(INamedFunction)).ToList();

            foreach (var type in EngineRegistrations.ModuleFunctionTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace))
            {
                var d = Assert.Single(registered, r => r.ImplementationType == type);
                Assert.Equal(ServiceLifetime.Scoped, d.Lifetime);
            }
            Assert.Equal("PEMS.Web.Functions", EngineRegistrations.FunctionNamespace);
        }
    }
}

namespace PEMS.Tests.Definitions.FunctionHome.Shop
{
    public sealed class CloseOrder : INamedFunction
    {
        public string Name => "shop.close-order";

        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Task.FromResult(NamedFunctionResult.Done);
    }

    public abstract class FunctionBase : INamedFunction
    {
        public abstract string Name { get; }

        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Task.FromResult(NamedFunctionResult.Done);
    }

    public sealed class NotAFunction
    {
        public string Name => "shop.not-a-function";
    }
}

namespace PEMS.Tests.Definitions.FunctionHome.Shop.Returns
{
    public sealed class Reopen : PEMS.Tests.Definitions.FunctionHome.Shop.FunctionBase
    {
        public override string Name => "shop.reopen";
    }
}

namespace PEMS.Tests.Definitions.FunctionHomeElsewhere
{
    public sealed class Stray : INamedFunction
    {
        public string Name => "shop.stray";

        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Task.FromResult(NamedFunctionResult.Done);
    }
}
