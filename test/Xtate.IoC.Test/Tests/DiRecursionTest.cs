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

// ReSharper disable ClassNeverInstantiated.Local
// ReSharper disable ClassNeverInstantiated.Global
// ReSharper disable UnusedMember.Global

namespace Xtate.IoC.Test;

[TestClass]
public class DiRecursionTest
{
	[TestMethod]
	public async Task Recursion_ShouldThrowDependencyInjectionException_WhenCircularDependencyDetected()
	{
		// Arrange
		var serviceCollection = new ServiceCollection();
		serviceCollection.AddType<R1>();
		serviceCollection.AddType<R2>();
		serviceCollection.AddImplementationSync<RecursionDetector>().For<IServiceProviderActions>();
		var serviceProvider = serviceCollection.BuildProvider();

		// Act & Assert
		await Assert.ThrowsExactlyAsync<DependencyInjectionException>(async () => await serviceProvider.GetRequiredService<R1>());
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public void RecursiveSyncFactory_ShouldThrowBeforeSecondInvocation(SharedWithin lifetime)
	{
		var calls = 0;
		var services = new ServiceCollection();
		services.AddShared(lifetime, Create);
		using var provider = new ServiceProvider(services);

		var error = Assert.ThrowsExactly<DependencyInjectionException>(provider.GetRequiredServiceSync<object>);

		Assert.AreEqual(Resources.Exception_RecursiveDependencyDetected, error.Message);
		Assert.AreEqual(expected: 1, calls);

		return;

		object Create(IServiceProvider sp) => ++ calls == 1 ? sp.GetRequiredServiceSync<object>() : new object();
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task IndirectAsyncRecursion_WithSameArgument_ShouldThrowBeforeSecondInvocation(SharedWithin lifetime)
	{
		var calls = 0;
		var services = new ServiceCollection();
		services.AddShared<object, int>(lifetime, Create);
		services.AddTransient<string, int>(async (sp, key) => (await sp.GetRequiredService<object, int>(key)).ToString()!);
		await using var provider = new ServiceProvider(services);

		var error = await Assert.ThrowsExactlyAsync<DependencyInjectionException>(async () => await provider.GetRequiredService<object, int>(1));

		Assert.AreEqual(Resources.Exception_RecursiveDependencyDetected, error.Message);
		Assert.AreEqual(expected: 1, calls);

		async ValueTask<object> Create(IServiceProvider sp, int key)
		{
			if (++ calls == 1)
			{
				return await sp.GetRequiredService<string, int>(key);
			}

			return new object();
		}
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public void NestedResolution_WithDifferentArgument_ShouldCacheEachInstance(SharedWithin lifetime)
	{
		var calls = 0;
		var services = new ServiceCollection();
		services.AddShared<object, int>(lifetime, Create);
		using var provider = new ServiceProvider(services);

		var parent = (object[])provider.GetRequiredServiceSync<object, int>(1);

		Assert.AreSame(parent[0], provider.GetRequiredServiceSync<object, int>(2));
		Assert.AreSame(parent, provider.GetRequiredServiceSync<object, int>(1));
		Assert.AreEqual(expected: 2, calls);

		object Create(IServiceProvider sp, int key)
		{
			calls ++;

			return key == 1 ? new[] { sp.GetRequiredServiceSync<object, int>(2) } : new object();
		}
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task IndependentRequest_WhileFactoryIsPending_ShouldShareResult(SharedWithin lifetime)
	{
		var calls = 0;
		var completion = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var services = new ServiceCollection();
		services.AddShared<object>(
			lifetime, _ =>
					  {
						  calls ++;

						  return new ValueTask<object>(completion.Task);
					  });
		await using var provider = new ServiceProvider(services);

		var first = provider.GetRequiredService<object>();
		var second = provider.GetRequiredService<object>();
		completion.SetResult(new object());

		Assert.AreSame(await first, await second);
		Assert.AreEqual(expected: 1, calls);
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope, false)]
	[DataRow(SharedWithin.Scope, true)]
	[DataRow(SharedWithin.Container, false)]
	[DataRow(SharedWithin.Container, true)]
	[SuppressMessage(category: "ReSharper", checkId: "AccessToDisposedClosure")]
	public void SynchronousFactoryFailure_ShouldAllowRetry(SharedWithin lifetime, bool withArgument)
	{
		var calls = 0;
		var services = new ServiceCollection();

		if (withArgument)
		{
			services.AddShared<object, int>(lifetime, (_, _) => Create());
		}
		else
		{
			services.AddShared<object>(lifetime, _ => Create());
		}

		using var provider = new ServiceProvider(services);

		Assert.ThrowsExactly<InvalidOperationException>(Resolve);
		var instance = Resolve();

		Assert.AreSame(instance, Resolve());
		Assert.AreEqual(expected: 2, calls);

		return;

		object Resolve() => withArgument ? provider.GetRequiredServiceSync<object, int>(1) : provider.GetRequiredServiceSync<object>();

		object Create() => ++ calls == 1 ? throw new InvalidOperationException() : new object();
	}

	private class RecursionDetector : IServiceProviderActions
	{
		private int _level;

	#region Interface IServiceProviderActions

		public IServiceProviderDataActions? RegisterServices(int _) => null;

		public IServiceProviderDataActions? Event(ActionsEventType type, ref ActionsContext context)
		{
			// ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
			switch (type)
			{
				case ActionsEventType.FactoryCalling:
					if (_level ++ > 20)
					{
						throw new DependencyInjectionException();
					}

					break;

				case ActionsEventType.FactoryCalled:
					_level --;

					break;
			}

			return null;
		}

	#endregion
	}

	[ExcludeFromCodeCoverage]
	public class R1(R2 r2)
	{
		public R2 Unknown { get; } = r2;
	}

	[ExcludeFromCodeCoverage]
	public class R2(R1 r1)
	{
		public R1 Unknown { get; } = r1;
	}
}