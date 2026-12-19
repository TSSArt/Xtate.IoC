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

using System.Threading;
using Moq;

namespace Xtate.IoC.Test;

[TestClass]
public class ExistingServiceTest
{
	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task LookupUsesTheResolvedAliasScopeAndArgument(SharedWithin lifetime)
	{
		await using var container = Container.Create(services =>
														 services.AddSharedImplementationSync<Worker, string>(lifetime).For<IWorker>().For<Worker>());
		await using var child = container.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope();
		var provider = child.ServiceProvider;

		Assert.IsNull(await provider.GetServiceIfCreated<IWorker, string>("first"));
		var worker = provider.GetRequiredServiceSync<IWorker, string>("first");
		Assert.AreSame(worker, await provider.GetServiceIfCreated<IWorker, string>("first"));
		Assert.AreSame(worker, provider.GetServiceIfCreatedSync<IWorker, string>("first"));
		Assert.IsNull(provider.GetServiceIfCreatedSync<IWorker, string>("second"));
		Assert.AreSame(lifetime == SharedWithin.Container ? worker : null, await container.GetServiceIfCreated<IWorker, string>("first"));

		Assert.IsNull(provider.GetServiceIfCreatedSync<Worker, string>("first"));
		Assert.AreSame(worker, provider.GetRequiredServiceSync<Worker, string>("first"));
		Assert.AreSame(worker, provider.GetServiceIfCreatedSync<Worker, string>("first"));
	}

	[TestMethod]
	public async Task AliasLookupUsesNormalInitializationWithoutCallingTheFactoryAgain()
	{
		await using var container = Container.Create(services =>
														 services.AddSharedImplementation<AsyncWorker>(SharedWithin.Scope).For<IAsyncInitialization>());

		Assert.IsNull(await container.GetServiceIfCreated<IAsyncInitialization>());
		var worker = (AsyncWorker)await container.GetRequiredService<IAsyncInitialization>();
		var calls = worker.Calls;
		Assert.AreSame(worker, await container.GetServiceIfCreated<IAsyncInitialization>());
		Assert.AreEqual(calls + 1, worker.Calls);
		Assert.ThrowsExactly<DependencyInjectionException>(() => container.GetServiceIfCreatedSync<IAsyncInitialization>());
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task EntryLookupUsesTheFactoryArgumentAndRespectsDisposal(SharedWithin lifetime)
	{
		ImplementationEntry entry;

		await using (var container = Container.Create(services => services.AddShared<object, string?>(lifetime, (_, _) => new object())))
		{
			entry = container.GetImplementationEntry(TypeKey.ServiceKey<object, string?>())!;
			Assert.IsNull(await entry.GetServiceIfCreated<object, string?>(null));
			Assert.IsNull(entry.GetServiceIfCreatedSync<object, string?>(null));

			var instance = entry.GetRequiredServiceSync<object, string?>(null);
			Assert.AreSame(instance, await entry.GetServiceIfCreated<object, string?>(null));
			Assert.AreSame(instance, entry.GetServiceIfCreatedSync<object, string?>(null));
			Assert.IsNull(entry.GetServiceIfCreatedSync<object, string?>("other"));
		}

		Assert.IsNull(await entry.GetServiceIfCreated<object, string?>(null));
		Assert.IsNull(entry.GetServiceIfCreatedSync<object, string?>(null));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task LookupReturnsNullWhenARequestActionDisposesTheProvider(bool synchronous)
	{
		var actions = new Mock<IServiceProviderActions>();
		await using var container = Container.Create(services =>
													 {
														 services.AddConstant(actions.Object);
														 services.AddShared<object>(SharedWithin.Scope, _ => new object());
													 });
		container.GetRequiredServiceSync<object>();
		var entry = container.GetImplementationEntry(TypeKey.ServiceKey<object, ValueTuple>())!;
		actions.Setup(a => a.Event(ActionsEventType.ServiceRequesting, ref It.Ref<ActionsContext>.IsAny)).Callback(container.Dispose);

		Assert.IsNull(synchronous ? container.GetServiceIfCreatedSync<object>() : await container.GetServiceIfCreated<object>());

		actions.Invocations.Clear();
		Assert.IsNull(entry.GetServiceIfCreatedSync<object, ValueTuple>(default));
		Assert.IsNull(await entry.GetServiceIfCreated<object, ValueTuple>(default));
		actions.VerifyNoOtherCalls();
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task LookupSkipsPendingFactoryButAwaitsInitialization(SharedWithin lifetime)
	{
		var releaseFactory = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var worker = new InitializingWorker();
		var factoryCalls = 0;

		await using var container = Container.Create(services =>
													 {
														 services.AddShared<InitializingWorker>(
															 lifetime, async provider =>
																	   {
																		   factoryCalls ++;
																		   Assert.IsNull(provider.GetServiceIfCreatedSync<InitializingWorker>());
																		   await releaseFactory.Task;

																		   return worker;
																	   });
													 });

		Assert.IsNull(container.GetServiceIfCreatedSync<InitializingWorker>());
		Assert.IsNull(await container.GetServiceIfCreated<InitializingWorker>());
		Assert.AreEqual(expected: 0, factoryCalls);

		var resolving = container.GetRequiredService<InitializingWorker>().AsTask();
		Assert.AreEqual(expected: 1, factoryCalls);
		Assert.IsNull(container.GetServiceIfCreatedSync<InitializingWorker>());

		var pending = container.GetServiceIfCreated<InitializingWorker>();
		Assert.IsTrue(pending.IsCompletedSuccessfully);
		Assert.IsNull(await pending);

		releaseFactory.SetResult(true);
		await worker.Initializing.Task;
		var lookup = container.GetServiceIfCreated<InitializingWorker>();
		Assert.IsFalse(lookup.IsCompleted);
		Assert.AreEqual(expected: 2, worker.Calls);
		Assert.ThrowsExactly<DependencyInjectionException>(container.GetServiceIfCreatedSync<InitializingWorker>);

		worker.Initialized.SetResult(true);
		Assert.AreSame(worker, await resolving);
		Assert.AreSame(worker, await lookup);
		Assert.AreSame(worker, await container.GetServiceIfCreated<InitializingWorker>());
		Assert.AreEqual(expected: 3, worker.Calls);
		Assert.AreEqual(expected: 1, factoryCalls);
	}

	[TestMethod]
	public async Task LookupRespectsTheScopeAndTheSelectedRegistration()
	{
		await using var container = Container.Create(services =>
													 {
														 services.AddShared<string>(SharedWithin.Scope, _ => new string(c: 's', count: 1));
														 services.AddShared<object>(SharedWithin.Container, _ => new object());
													 });
		var scopeFactory = container.GetRequiredServiceSync<IServiceScopeFactory>();
		await using var sibling = scopeFactory.CreateScope();
		IServiceProvider provider;

		await using (var scope = scopeFactory.CreateScope())
		{
			provider = scope.ServiceProvider;

			Assert.IsNull(sibling.ServiceProvider.GetServiceIfCreatedSync<string>());
			Assert.AreSame(provider.GetRequiredServiceSync<string>(), provider.GetServiceIfCreatedSync<string>());
			Assert.IsNull(sibling.ServiceProvider.GetServiceIfCreatedSync<string>());
			Assert.IsNull(container.GetServiceIfCreatedSync<string>());

			var singleton = provider.GetRequiredServiceSync<object>();
			Assert.AreSame(singleton, sibling.ServiceProvider.GetServiceIfCreatedSync<object>());
			Assert.AreSame(singleton, container.GetServiceIfCreatedSync<object>());
		}

		Assert.IsNull(provider.GetServiceIfCreatedSync<string>());
		Assert.IsNull(await provider.GetServiceIfCreated<string>());

		await using var overlay = scopeFactory.CreateScope(services =>
														   {
															   services.AddTransient<object>(_ => new object());
															   services.AddForwarding<string>(_ => "forwarded");
														   });
		overlay.ServiceProvider.GetRequiredServiceSync<object>();
		overlay.ServiceProvider.GetRequiredServiceSync<string>();
		Assert.IsNull(await overlay.ServiceProvider.GetServiceIfCreated<object>());
		Assert.IsNull(overlay.ServiceProvider.GetServiceIfCreatedSync<string>());
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task LookupReadsOtherKeysWhileTheFactoryHoldsTheLock(SharedWithin lifetime)
	{
		var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var release = new ManualResetEventSlim();
		await using var container = Container.Create(services => services.AddShared<object, int>(lifetime, Create));
		var first = container.GetRequiredServiceSync<object, int>(1);

		// ReSharper disable once AccessToDisposedClosure
		var pending = Task.Run(() => container.GetRequiredServiceSync<object, int>(2));
		object second;

		try
		{
			Assert.AreSame(started.Task, await Task.WhenAny(started.Task, pending));
			Assert.AreSame(first, container.GetServiceIfCreatedSync<object, int>(1));
			Assert.IsNull(await container.GetServiceIfCreated<object, int>(2));
		}
		finally
		{
			release.Set();
			second = await pending;
		}

		Assert.AreSame(second, await container.GetServiceIfCreated<object, int>(2));

		object Create(IServiceProvider _, int key)
		{
			if (key == 2)
			{
				started.SetResult(true);

				// ReSharper disable once AccessToDisposedClosure
				Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(10)), message: "Lookup blocked on the factory lock.");
			}

			return new object();
		}
	}

	[TestMethod]
	public async Task LookupDoesNotRetryAnAsyncFactoryThatReturnedNull()
	{
		var completion = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
		var calls = 0;
		await using var container = Container.Create(services => services.AddShared<object?>(
														 SharedWithin.Scope, _ =>
																			 {
																				 calls ++;

																				 return new ValueTask<object?>(completion.Task);
																			 }));

		var request = container.GetRequiredService<object>();
		completion.SetResult(null);
		await Assert.ThrowsExactlyAsync<MissedServiceException>(async () => await request);
		Assert.IsNull(await container.GetServiceIfCreated<object>());
		Assert.IsNull(container.GetServiceIfCreatedSync<object>());
		Assert.AreEqual(expected: 1, calls);
	}

	[TestMethod]
	public async Task LookupMatchesTheArgumentsUsedToResolveTheService()
	{
		await using var container = Container.Create(services =>
													 {
														 services.AddShared<object, (int, string?)>(SharedWithin.Scope, (_, _) => new object());
														 services.AddShared<object, int, int, int>(
															 SharedWithin.Scope, (_, _, _,
																				  _) => new object());
														 services.AddShared<object, int, int, int, int>(
															 SharedWithin.Container, (_, _, _,
																					  _, _) => new object());
													 });

		Assert.IsNull(container.GetServiceIfCreatedSync<object, int, string?>(arg1: 1, arg2: null));
		var value = await container.GetRequiredService<object, int, string?>(arg1: 1, arg2: null);

		Assert.AreSame(value, container.GetServiceIfCreatedSync<object, int, string?>(arg1: 1, arg2: null));
		Assert.AreSame(value, await container.GetServiceIfCreated<object, int, string?>(arg1: 1, arg2: null));
		Assert.IsNull(container.GetServiceIfCreatedSync<object, int, string?>(arg1: 1, arg2: "other"));

		var three = await container.GetRequiredService<object, int, int, int>(arg1: 1, arg2: 2, arg3: 3);
		var four = await container.GetRequiredService<object, int, int, int, int>(arg1: 1, arg2: 2, arg3: 3, arg4: 4);
		Assert.AreSame(three, container.GetServiceIfCreatedSync<object, int, int, int>(arg1: 1, arg2: 2, arg3: 3));
		Assert.AreSame(three, await container.GetServiceIfCreated<object, int, int, int>(arg1: 1, arg2: 2, arg3: 3));
		Assert.AreSame(four, container.GetServiceIfCreatedSync<object, int, int, int, int>(arg1: 1, arg2: 2, arg3: 3, arg4: 4));
		Assert.AreSame(four, await container.GetServiceIfCreated<object, int, int, int, int>(arg1: 1, arg2: 2, arg3: 3, arg4: 4));
		Assert.IsNull(await container.GetServiceIfCreated<object, int, int, int, int>(arg1: 1, arg2: 2, arg3: 3, arg4: 5));
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task LookupRecognizesATaskRegisteredAsAService(SharedWithin lifetime)
	{
		var service = Task.FromResult(new object());

		await using var container = Container.Create(services =>
													 {
														 services.AddShared<object>(lifetime, _ => service);
														 services.AddShared<object, int>(lifetime, (_, _) => service);
													 });

		Assert.IsNull(container.GetServiceIfCreatedSync<object>());
		Assert.IsNull(container.GetServiceIfCreatedSync<object, int>(1));
		Assert.AreSame(service, container.GetRequiredServiceSync<object>());
		Assert.AreSame(service, container.GetRequiredServiceSync<object, int>(1));
		Assert.AreSame(service, container.GetServiceIfCreatedSync<object>());
		Assert.AreSame(service, await container.GetServiceIfCreated<object, int>(1));
		Assert.AreSame(service, await container.GetRequiredService<object>());
		Assert.AreSame(service, await container.GetRequiredService<object, int>(1));
	}

	[TestMethod]
	public async Task LookupPropagatesInitializationFailure()
	{
		var worker = new InitializingWorker();
		worker.Initialized.SetException(new InvalidOperationException("Initialization failed."));

		await using var container = Container.Create(services =>
														 services.AddShared<InitializingWorker>(SharedWithin.Scope, _ => worker));

		await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await container.GetRequiredService<InitializingWorker>());
		await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await container.GetServiceIfCreated<InitializingWorker>());
		Assert.AreEqual(expected: 2, worker.Calls);
	}

	[TestMethod]
	public async Task LookupUsesTheRequestingScopesInitializationHandler()
	{
		var worker = new InitializingWorker();
		await using var container = Container.Create(services =>
														 services.AddShared<InitializingWorker>(SharedWithin.Container, _ => worker));
		var scopeFactory = container.GetRequiredServiceSync<IServiceScopeFactory>();
		await using var scope = scopeFactory.CreateScope(services => services.AddConstant<IInitializationHandler?>(null));

		Assert.AreSame(worker, await scope.ServiceProvider.GetRequiredService<InitializingWorker>());
		Assert.AreSame(worker, scope.ServiceProvider.GetServiceIfCreatedSync<InitializingWorker>());
		Assert.AreSame(worker, await scope.ServiceProvider.GetServiceIfCreated<InitializingWorker>());
		Assert.AreEqual(expected: 0, worker.Calls);

		worker.Initialized.SetResult(true);
		Assert.AreSame(worker, await container.GetServiceIfCreated<InitializingWorker>());
		Assert.AreEqual(expected: 1, worker.Calls);
	}

	[TestMethod]
	public async Task FailedAndCanceledFactoriesHaveNoCreatedResult()
	{
		await using var container = Container.Create(services =>
													 {
														 services.AddShared<object>(SharedWithin.Scope, _ => new ValueTask<object>(Task.FromException<object>(new InvalidOperationException())));
														 services.AddShared<object, int>(
															 SharedWithin.Container, (_, _) => new ValueTask<object>(Task.FromCanceled<object>(new CancellationToken(canceled: true))));
													 });

		await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await container.GetRequiredService<object>());
		await Assert.ThrowsAsync<OperationCanceledException>(async () => await container.GetRequiredService<object, int>(1));
		Assert.IsNull(await container.GetServiceIfCreated<object>());
		Assert.IsNull(container.GetServiceIfCreatedSync<object>());
		Assert.IsNull(await container.GetServiceIfCreated<object, int>(1));
		Assert.IsNull(container.GetServiceIfCreatedSync<object, int>(1));
	}

	[TestMethod]
	public async Task LookupRunsRequestActionsAndCustomInitializationWithoutFactoryActions()
	{
		var actions = new Mock<IServiceProviderActions>();
		var handler = new Mock<IInitializationHandler>();
		var value = new object();
		await using var container = Container.Create(services =>
													 {
														 services.AddConstant(actions.Object);
														 services.AddConstant(handler.Object);
														 services.AddShared<object>(SharedWithin.Scope, _ => new ValueTask<object>(value));
													 });
		Assert.AreSame(value, await container.GetRequiredService<object>());
		actions.Invocations.Clear();
		handler.Invocations.Clear();

		Assert.IsNull(container.GetServiceIfCreatedSync<string>());
		Assert.IsNull(await container.GetServiceIfCreated<string>());
		actions.VerifyNoOtherCalls();
		handler.VerifyNoOtherCalls();

		Assert.AreSame(value, container.GetServiceIfCreatedSync<object>());
		handler.Setup(h => h.Initialize(value)).Returns(true);
		Assert.AreSame(value, await container.GetServiceIfCreated<object>());
		handler.Verify(h => h.Initialize(value), Times.Exactly(2));
		handler.Verify(h => h.InitializeAsync(value), Times.Once);
		actions.Verify(a => a.Event(ActionsEventType.ServiceRequested, ref It.Ref<ActionsContext>.IsAny), Times.Exactly(2));
		actions.Verify(a => a.Event(ActionsEventType.FactoryCalling, ref It.Ref<ActionsContext>.IsAny), Times.Never);
	}

	private interface IWorker;

	private sealed class Worker(string name) : IWorker
	{
		public string Name { get; } = name;
	}

	private sealed class AsyncWorker : IAsyncInitialization
	{
		public int Calls { get; private set; }

	#region Interface IAsyncInitialization

		public ValueTask InitializeAsync()
		{
			Calls ++;

			return default;
		}

	#endregion
	}

	private sealed class InitializingWorker : IAsyncInitialization
	{
		public int Calls { get; private set; }

		public TaskCompletionSource<bool> Initializing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource<bool> Initialized { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

	#region Interface IAsyncInitialization

		public ValueTask InitializeAsync()
		{
			Calls ++;
			Initializing.TrySetResult(true);

			return new ValueTask(Initialized.Task);
		}

	#endregion
	}
}