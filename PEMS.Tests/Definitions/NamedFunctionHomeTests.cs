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

        [Theory]
        [InlineData("FailureMode", "Create", "MaintenanceMasterData.Create")]
        [InlineData("FailureModePage", "One", "MaintenanceMasterData.Edit")]
        [InlineData("MaintenanceMasterData", "MoveGroup", "MaintenanceMasterData.Edit")]
        [InlineData("MaintenanceStrategy", "Review", "MaintenanceStrategy.Approve")]
        [InlineData("StrategyPage", "CoverageSummary", "MaintenanceStrategy.View")]
        [InlineData("StrategyForm", "Candidates", "MaintenanceStrategy.Approve")]
        [InlineData("StrategyImport", "ImportStrategies", "MaintenanceStrategy.Create")]
        [InlineData("Team", "MoveTeamNode", "Team.Edit")]
        [InlineData("Team", "List", "Team.View")]
        public void SCRUM_1319_the_product_scan_runs_an_operation_of_the_home_on_its_class_with_the_permission_it_had(string model, string action, string permission)
        {
            var operation = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get(model, action);

            Assert.NotNull(operation);
            Assert.Equal(permission, operation!.Permission);
            Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
            Assert.False(operation.ServiceType.IsInterface);
        }

        [Fact]
        public void SCRUM_1250_the_moc_operations_are_gone_with_their_code_the_model_moc_change_serves_them()
        {
            var catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);

            Assert.Null(catalog.Get("MocPage", "List"));
            Assert.Null(catalog.Get("MOC", "Raise"));
        }

        [Fact]
        public void SCRUM_1319_a_scan_of_another_assembly_does_not_take_the_operations_of_the_home()
        {
            Assert.Null(OperationCatalog.Scan(typeof(NamedFunctionHomeTests).Assembly).Get("FailureMode", "Create"));
        }

        [Fact]
        public void SCRUM_1319_the_engines_register_each_module_class_of_the_home_scoped_as_itself_and_as_its_contracts()
        {
            var services = new ServiceCollection();
            EngineRegistrations.AddModelEngines(services);
            var types = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

            Assert.Contains(types, t => t.Name == "TeamFunctions");
            Assert.DoesNotContain(types, t => t.Name == "MOCService");      // SCRUM-1250: MOC is the model moc.change, its class is gone
            Assert.DoesNotContain(types, t => t.Name == "TeamRow");          // a record of rows is no module class
            foreach (var type in types)
            {
                Assert.Contains(services, d => d.ServiceType == type && d.ImplementationType == type && d.Lifetime == ServiceLifetime.Scoped);
                foreach (var contract in EngineRegistrations.ModuleContracts(type))
                    Assert.Contains(services, d => d.ServiceType == contract && d.ImplementationFactory is not null && d.Lifetime == ServiceLifetime.Scoped);
            }
            var kinds = services.Where(d => d.ServiceType == typeof(PEMS.Application.Imports.IImportPreviewKind)).ToList();
            Assert.True(kinds.Count >= 2);                                    // the strategy and the assignment workbooks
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
