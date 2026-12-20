// Copyright © 2019-2026 Sergii Artemenko
//
// This file is part of the Xtate project. <https://xtate.net/>
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.IO;

namespace Xtate.IoC.Test;

/// <summary>
///     An instance shared within the container is one for every scope, so it takes its dependencies from the provider it is
///     registered in, not from the scope that asks for it first: a service of that scope must not live on in it.
/// </summary>
[TestClass]
public class ContainerSharedDependenciesTest
{
	[TestMethod]
	public async Task ContainerSharedInstance_DoesNotTakeAServiceOfTheScopeThatAsksFirst()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedType<Holder>(SharedWithin.Container);
														 services.AddType<Dependency>();
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = await scope.ServiceProvider.GetRequiredService<Holder>();

		Assert.IsNull(holder.Dependency.Marker);
	}

	[TestMethod]
	public async Task ContainerSharedInstance_TakesTheServicesOfTheProviderItIsRegisteredIn()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedType<Holder>(SharedWithin.Container);
														 services.AddType<Dependency>();
														 services.AddConstant(new Marker("container"));
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = await scope.ServiceProvider.GetRequiredService<Holder>();

		Assert.AreEqual(expected: "container", holder.Dependency.Marker?.Value);
		Assert.AreSame(holder, await container.GetRequiredService<Holder>());
	}

	[TestMethod]
	public async Task ContainerSharedInstanceMadeSynchronously_DoesNotTakeAServiceOfTheScopeThatAsksFirst()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedTypeSync<Holder>(SharedWithin.Container);
														 services.AddTypeSync<Dependency>();
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = scope.ServiceProvider.GetRequiredServiceSync<Holder>();

		Assert.IsNull(holder.Dependency.Marker);
	}

	[TestMethod]
	public async Task ContainerSharedInstanceWithAnArgument_DoesNotTakeAServiceOfTheScopeThatAsksFirst()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedType<HolderWithArgument, string>(SharedWithin.Container);
														 services.AddType<Dependency>();
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = await scope.ServiceProvider.GetRequiredService<HolderWithArgument, string>("argument");

		Assert.AreEqual(expected: "argument", holder.Argument);
		Assert.IsNull(holder.Dependency.Marker);
	}

	[TestMethod]
	public async Task ContainerSharedGenericInstance_DoesNotTakeAServiceOfTheScopeThatAsksFirst()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedType<GenericHolder<Any>>(SharedWithin.Container);
														 services.AddType<Dependency>();
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = await scope.ServiceProvider.GetRequiredService<GenericHolder<int>>();

		Assert.IsNull(holder.Dependency.Marker);
	}

	[TestMethod]
	public async Task ScopeSharedInstance_StillTakesTheServicesOfItsScope()
	{
		await using var container = Container.Create(static services =>
													 {
														 services.AddSharedType<Holder>(SharedWithin.Scope);
														 services.AddType<Dependency>();
													 });
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		var holder = await scope.ServiceProvider.GetRequiredService<Holder>();

		Assert.AreEqual(expected: "scope", holder.Dependency.Marker?.Value);
	}

	[TestMethod]
	public async Task ExternallyOwnedSingleton_UsesItsRegisteringScopeEvenWhenRequestedByAGrandchild()
	{
		await using var container = Container.Create(static services => services.AddConstant(new Marker("root")));
		await using var owner = container.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope(static services =>
		{
			services.AddConstant(new Marker("owner"));
			services.AddShared(SharedWithin.Container, static sp => sp.GetRequiredServiceSync<Marker>().Value, Option.DoNotDispose);
		});
		await using var child = owner.ServiceProvider.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope();
		await using var grandchild = child.ServiceProvider.GetRequiredServiceSync<IServiceScopeFactory>()
										  .CreateScope(static services => services.AddConstant(new Marker("grandchild")));

		var value = grandchild.ServiceProvider.GetRequiredServiceSync<string>();

		Assert.AreEqual(expected: "owner", value);
		Assert.AreSame(value, owner.ServiceProvider.GetRequiredServiceSync<string>());
	}

	[TestMethod]
	public async Task ContainerSharedInstance_RequiredDependencyCannotBeSuppliedByTheRequestingScope()
	{
		await using var container = Container.Create(static services =>
			services.AddShared(SharedWithin.Container, static sp => sp.GetRequiredServiceSync<Marker>().Value));
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		Assert.ThrowsExactly<MissedServiceException>(() => scope.ServiceProvider.GetRequiredServiceSync<string>());
		Assert.IsNull(container.GetServiceIfCreatedSync<string>());
	}

	[TestMethod]
	public async Task ContainerSharedInstance_ScopedDependencyLivesUntilItsOwnerIsDisposed()
	{
		MemoryStream dependency;
		await using (var container = Container.Create(static services =>
		{
			services.AddShared(SharedWithin.Scope, static _ => new MemoryStream());
			services.AddShared(SharedWithin.Container, static sp => Tuple.Create(sp.GetRequiredServiceSync<MemoryStream>()));
		}))
		{
			await using (var scope = container.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope())
			{
				dependency = scope.ServiceProvider.GetRequiredServiceSync<Tuple<MemoryStream>>().Item1;
				Assert.AreNotSame(dependency, scope.ServiceProvider.GetRequiredServiceSync<MemoryStream>());
			}

			Assert.IsTrue(dependency.CanRead);
			Assert.AreSame(dependency, container.GetRequiredServiceSync<MemoryStream>());
		}

		Assert.IsFalse(dependency.CanRead);
	}

	[TestMethod]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task ContainerSharedDecorator_UsesOwnerForDependencies(bool asyncDecorator, bool deferInnerService)
	{
		var inner = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		await using var container = Container.Create(services =>
		{
			services.AddConstant(new Marker("owner"));
			services.AddTransient<string>(async sp => await inner.Task + sp.GetRequiredServiceSync<Marker>().Value);

			if (asyncDecorator)
			{
				services.AddSharedDecorator<string>(SharedWithin.Container, static async (sp, value) =>
					value + "-" + (await sp.GetRequiredService<Marker>()).Value);
			}
			else
			{
				services.AddSharedDecorator<string>(SharedWithin.Container, static (sp, value) =>
					value + "-" + sp.GetRequiredServiceSync<Marker>().Value);
			}
		});
		await using var scope = CreateScopeWithMarker(container, value: "scope");

		if (!deferInnerService)
		{
			inner.SetResult("inner-");
		}

		var request = scope.ServiceProvider.GetRequiredService<string>();
		if (deferInnerService)
		{
			Assert.IsFalse(request.IsCompleted);
			inner.SetResult("inner-");
		}

		var decorated = await request;
		Assert.AreEqual(expected: "inner-owner-owner", decorated);
		Assert.AreSame(decorated, await container.GetRequiredService<string>());
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task ContainerSharedDecorator_ResolvesTheDecoratedServiceFromItsOwner(bool withActions)
	{
		await using var container = Container.Create(static services =>
		{
			services.AddConstant(new Marker("owner"));
			services.AddTransient(static sp => sp.GetRequiredServiceSync<Marker>().Value);
			services.AddSharedDecorator<string>(SharedWithin.Container, static (_, value) => "decorated-" + value);
		});
		await using var scope = container.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope(services =>
		{
			services.AddConstant(new Marker("scope"));
			if (withActions)
			{
				services.AddConstant(Moq.Mock.Of<IServiceProviderActions>());
			}
		});

		var decorated = scope.ServiceProvider.GetRequiredServiceSync<string>();

		Assert.AreEqual(expected: "decorated-owner", decorated);
		Assert.AreSame(decorated, container.GetRequiredServiceSync<string>());
	}

	private static IServiceScope CreateScopeWithMarker(Container container, string value) =>
		container.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope(services => services.AddConstant(new Marker(value)));

	[UsedImplicitly]
	public sealed record Marker(string Value);

	[UsedImplicitly]
	public sealed class Dependency
	{
		public required Marker? Marker { get; [UsedImplicitly] init; }
	}

	[UsedImplicitly]
	public sealed class Holder
	{
		public required Dependency Dependency { get; [UsedImplicitly] init; }
	}

	[UsedImplicitly]
	public sealed class HolderWithArgument(string argument)
	{
		public string Argument { get; } = argument;

		public required Dependency Dependency { get; [UsedImplicitly] init; }
	}

	[UsedImplicitly]
	public sealed class GenericHolder<[UsedImplicitly] T>
	{
		public required Dependency Dependency { get; [UsedImplicitly] init; }
	}
}
