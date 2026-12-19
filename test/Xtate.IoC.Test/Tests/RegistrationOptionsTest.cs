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

namespace Xtate.IoC.Test;

[TestClass]
public class RegistrationOptionsTest
{
	private const Option Fallback = Option.IfNotRegistered;

	[TestMethod]
	public async Task DelegateRegistrationsGuardEachArgumentSignature()
	{
		await using var container = Container.Create(services =>
													 {
														 services.AddConstant(value: "zero", Fallback);
														 services.AddConstant(new ValueTask<string>("skipped"), Fallback);
														 services.AddConstant(new ValueTask<int>(11), Fallback);
														 services.AddConstant(value: 12, Fallback);

														 services.AddShared<string, int>(SharedWithin.Scope, (_, arg1) => new ValueTask<string>($"one {arg1}"), Fallback);
														 services.AddShared<string, int>(SharedWithin.Scope, (_, _) => "skipped", Fallback);

														 services.AddTransient<string, int, int>((_, arg1, arg2) => $"two {arg1} {arg2}", Fallback);
														 services.AddTransient<string, int, int>((_, _, _) => new ValueTask<string>("skipped"), Fallback);

														 services.AddForwarding<string, int, int, int>(
															 (_, arg1, arg2,
															  arg3) => new ValueTask<string>($"three {arg1} {arg2} {arg3}"), Fallback);
														 services.AddForwarding<string, int, int, int>(
															 (_, _, _,
															  _) => "skipped", Fallback);

														 services.AddShared<string, int, int, int, int>(
															 SharedWithin.Container, (_, arg1, arg2,
																					  arg3, arg4) => $"four {arg1} {arg2} {arg3} {arg4}", Fallback);
														 services.AddShared<string, int, int, int, int>(
															 SharedWithin.Container, (_, _, _,
																					  _, _) => new ValueTask<string>("skipped"), Fallback);
													 });

		Assert.AreEqual(expected: "zero", container.GetRequiredServiceSync<string>());
		Assert.AreEqual(expected: 11, await container.GetRequiredService<int>());
		Assert.AreEqual(expected: "one 1", await container.GetRequiredService<string, int>(1));
		Assert.AreEqual(expected: "two 1 2", container.GetRequiredServiceSync<string, int, int>(arg1: 1, arg2: 2));
		Assert.AreEqual(expected: "three 1 2 3", await container.GetRequiredService<string, int, int, int>(arg1: 1, arg2: 2, arg3: 3));
		Assert.AreEqual(expected: "four 1 2 3 4", container.GetRequiredServiceSync<string, int, int, int, int>(arg1: 1, arg2: 2, arg3: 3, arg4: 4));
	}

	[TestMethod]
	public async Task FallbackRespectsRegistrationInheritedFromTheParent()
	{
		await using var container = Container.Create(services => services.AddConstant("parent"));
		var scopes = container.GetRequiredServiceSync<IServiceScopeFactory>();
		await using var scope = scopes.CreateScope(services =>
												   {
													   services.AddForwarding<string>(_ => "fallback", Fallback);
													   services.AddTypeSync<string>(Fallback);
													   services.AddSharedType<string>(SharedWithin.Scope, Fallback);
												   });

		Assert.AreEqual(expected: "parent", scope.ServiceProvider.GetRequiredServiceSync<string>());
	}

	[TestMethod]
	public void FallbackSkipsIncompatibleAliasesButStillValidatesOptions()
	{
		var services = new ServiceCollection();
		services.AddConstant("existing");
		var implementation = services.AddImplementation<DisposableService>();

		implementation.For<string>(Fallback);
		Assert.ThrowsExactly<ArgumentException>(() => implementation.For<string>(Fallback | Option.DoNotDispose));
		Assert.ThrowsExactly<DependencyInjectionException>(() => implementation.For<string>());

		using var container = new Container(services);
		Assert.AreEqual(expected: "existing", container.GetRequiredServiceSync<string>());
	}

	[TestMethod]
	[DataRow(InstanceScope.ScopedExternal)]
	[DataRow(InstanceScope.SingletonExternal)]
	public async Task DoNotDisposePreservesAnAlreadyExternalImplementation(InstanceScope scope)
	{
		DisposableService service;

		await using (var container = Container.Create(services =>
													  {
														  var implementation = new ServiceImplementation<DisposableService, ValueTuple>(
															  services, scope, synchronous: false, Fallback | Option.DoNotDispose);
														  implementation.For<DisposableService>().For<IDisposable>();
													  }))
		{
			service = await container.GetRequiredService<DisposableService>();
			Assert.AreSame(service, await container.GetRequiredService<IDisposable>());
			Assert.AreSame(service, await container.GetServiceIfCreated<DisposableService>());
			Assert.AreSame(service, container.GetServiceIfCreatedSync<IDisposable>());
		}

		Assert.IsFalse(service.Disposed);
	}

	[TestMethod]
	public async Task DoNotDisposePreservesLifetimeAndLeavesOwnershipWithTheCaller()
	{
		DisposableService typed;
		DisposableService shared;
		DisposableService transient;

		await using (var container = Container.Create(services =>
													  {
														  services.AddTypeSync<DisposableService>(Option.DoNotDispose);
														  services.AddShared<DisposableService, int>(
															  SharedWithin.Scope, (_, _) => new ValueTask<DisposableService>(new DisposableService()), Option.DoNotDispose);
														  services.AddTransient<DisposableService, string>((_, _) => new DisposableService(), Option.DoNotDispose);
													  }))
		{
			typed = container.GetRequiredServiceSync<DisposableService>();
			shared = await container.GetRequiredService<DisposableService, int>(1);
			transient = container.GetRequiredServiceSync<DisposableService, string>("key");

			Assert.AreSame(shared, await container.GetRequiredService<DisposableService, int>(1));
			Assert.AreNotSame(transient, container.GetRequiredServiceSync<DisposableService, string>("key"));
		}

		Assert.IsFalse(typed.Disposed);
		Assert.IsFalse(shared.Disposed);
		Assert.IsFalse(transient.Disposed);
	}

	[TestMethod]
	public async Task ImplementationOptionsApplyToTheObjectSharedByAllAliases()
	{
		DisposableService service;

		await using (var container = Container.Create(services =>
													  {
														  services.AddSharedImplementationSync<DisposableService>(SharedWithin.Container, Option.DoNotDispose).For<DisposableService>();
														  services.AddImplementationSync<DisposableService>(Fallback).For<IDisposable>();
													  }))
		{
			service = container.GetRequiredServiceSync<DisposableService>();

			Assert.AreSame(service, container.GetRequiredServiceSync<IDisposable>());
		}

		Assert.IsFalse(service.Disposed);
	}

	[TestMethod]
	public void SkippedSharedRegistrationDoesNotCacheATransientImplementation()
	{
		using var container = Container.Create(services =>
											   {
												   services.AddImplementationSync<DisposableService>();
												   services.AddSharedImplementationSync<DisposableService>(SharedWithin.Container, Fallback).For<IDisposable>();
											   });

		var first = container.GetRequiredServiceSync<IDisposable>();
		Assert.IsNull(container.GetServiceIfCreatedSync<IDisposable>());
		Assert.AreNotSame(first, container.GetRequiredServiceSync<IDisposable>());
	}

	[TestMethod]
	public async Task LookupDoesNotInvokeForwardingOrReturnTransientProductsOfSharedFactories()
	{
		var calls = 0;
		await using var container = Container.Create(services =>
													 {
														 services.AddSharedFactorySync<DisposableFactory>(SharedWithin.Scope).For<Product>();
														 services.AddForwarding<IDisposable>(provider =>
																							 {
																								 calls ++;

																								 return provider.GetRequiredServiceSync<Product>();
																							 });
														 services.AddImplementationSync<DisposableService>().For<DisposableService>();
													 });

		container.GetRequiredServiceSync<Product>();
		container.GetRequiredServiceSync<DisposableService>();
		Assert.IsNull(await container.GetServiceIfCreated<Product>());
		Assert.IsNull(container.GetServiceIfCreatedSync<DisposableService>());
		Assert.IsNull(await container.GetServiceIfCreated<IDisposable>());
		Assert.IsNull(container.GetServiceIfCreatedSync<IDisposable>());
		Assert.AreEqual(expected: 0, calls);
	}

	[TestMethod]
	public async Task FactoryAndProductHaveIndependentOwnershipOptions()
	{
		Product product;

		await using (var container = Container.Create(services =>
													  {
														  services.AddSharedFactorySync<DisposableFactory>(SharedWithin.Scope, Option.DoNotDispose).For<Product>(SharedWithin.Container);
														  services.AddFactorySync<DisposableFactory>(Fallback).For<Product>(Fallback);
													  }))
		{
			product = container.GetRequiredServiceSync<Product>();

			Assert.AreSame(product, container.GetRequiredServiceSync<Product>());
		}

		Assert.IsTrue(product.Disposed);
		Assert.IsFalse(product.Factory.Disposed);
	}

	[TestMethod]
	public void ForwardingAndConstantsRejectDoNotDispose()
	{
		var services = new ServiceCollection();

		Assert.ThrowsExactly<ArgumentException>(() => services.AddConstant(value: "value", Option.DoNotDispose));
		Assert.ThrowsExactly<ArgumentException>(() => services.AddConstant(new ValueTask<string>("value"), Option.DoNotDispose));
		Assert.ThrowsExactly<ArgumentException>(() => services.AddForwarding<string, int>((_, _) => "value", Option.DoNotDispose));
	}

	private class DisposableService : IDisposable
	{
		public bool Disposed { get; private set; }

	#region Interface IDisposable

		public void Dispose() => Disposed = true;

	#endregion
	}

	[InstantiatedByIoC]
	private sealed class DisposableFactory : DisposableService
	{
		[CalledByIoC]
		public Product Create() => new(this);
	}

	private sealed class Product(DisposableFactory factory) : DisposableService
	{
		public DisposableFactory Factory { get; } = factory;
	}
}