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

using Moq;

namespace Xtate.IoC.Test;

[TestClass]
public class ServiceProviderActionsTest
{
	[TestMethod]
	public async Task ThrowingRequestRunningCallback_ReportsTheSameFailureToTheCallerAndErrorCallback()
	{
		var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		var failure = new InvalidOperationException("request running");
		Exception? reported = null;
		var actions = new Mock<IServiceProviderActions>();
		actions.Setup(a => a.Event(ActionsEventType.ServiceRequestRunning, ref It.Ref<ActionsContext>.IsAny)).Throws(failure);
		actions.Setup(a => a.Event(ActionsEventType.ServiceRequestError, ref It.Ref<ActionsContext>.IsAny))
			   .Callback((ActionsEventType _, ref ActionsContext context) => { reported = context.Exception; });

		await using var provider = Container.Create(services =>
													{
														services.AddConstant(actions.Object);
														services.AddForwarding<string>(_ => new ValueTask<string>(completion.Task));
													});

		var request = provider.GetService<string>();
		completion.SetResult("value");
		var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await request);
		Assert.AreSame(failure, error);
		Assert.AreSame(failure, reported);
	}

	[TestMethod]
	public async Task PendingFactory_UsesTheRequestingScopesInitializationHandler()
	{
		var factory = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var instance = new object();
		var handler = new Mock<IInitializationHandler>();
		handler.Setup(h => h.Initialize(instance)).Returns(true);
		handler.Setup(h => h.InitializeAsync(instance)).Callback(() => started.SetResult(true)).Returns(new ValueTask(release.Task));

		await using var provider = Container.Create(services => services.AddTransient<object>(_ => new ValueTask<object>(factory.Task)));
		await using var child = provider.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope(services => services.AddConstant(handler.Object));
		var request = child.ServiceProvider.GetRequiredService<object>().AsTask();
		Assert.IsFalse(request.IsCompleted);
		factory.SetResult(instance);

		try
		{
			Assert.AreSame(started.Task, await Task.WhenAny(started.Task, request));
			Assert.IsFalse(request.IsCompleted);
		}
		finally
		{
			release.SetResult(true);
		}

		Assert.AreSame(instance, await request);
		handler.Verify(h => h.InitializeAsync(instance), Times.Once);
	}

	[TestMethod]
	public void SynchronousRequest_UnwindsNestedActionsInReverseOrder()
	{
		var events = new List<(string, ActionsEventType)>();
		using var provider = Container.Create(services =>
											  {
												  services.AddConstant(CreateActions("outer"));
												  services.AddConstant(CreateActions("inner"));
												  services.AddTransient<string>(_ => "value");
											  });

		_ = provider.GetRequiredServiceSync<string>();
		CollectionAssert.AreEqual(
			new[]
			{
				("outer", ActionsEventType.ServiceRequesting), ("inner", ActionsEventType.ServiceRequesting),
				("outer", ActionsEventType.FactoryCalling), ("inner", ActionsEventType.FactoryCalling),
				("inner", ActionsEventType.FactoryCalled), ("outer", ActionsEventType.FactoryCalled),
				("inner", ActionsEventType.ServiceRequested), ("outer", ActionsEventType.ServiceRequested)
			}, events);

		IServiceProviderActions CreateActions(string name)
		{
			var actions = new Mock<IServiceProviderActions>();
			actions.Setup(a => a.Event(It.IsAny<ActionsEventType>(), ref It.Ref<ActionsContext>.IsAny))
				   .Callback((ActionsEventType type, ref ActionsContext _) => events.Add((name, type)));

			return actions.Object;
		}
	}

	[TestMethod]
	public async Task RegisterServiceProviderActions_ShouldRegisterAndResolveServicesCorrectly()
	{
		// Arrange
		var dataActions = new Mock<IServiceProviderDataActions>();
		dataActions.Setup(providerDataActions => providerDataActions.Event(It.IsAny<ActionsEventType>(), ref It.Ref<DataActionsContext<IServiceProviderActions, ValueTuple>>.IsAny))
				   .Callback((ActionsEventType type, ref DataActionsContext<IServiceProviderActions, ValueTuple> ctx) =>
							 {
								 Assert.IsNotNull(ctx.TypeKey);

								 if (type is ActionsEventType.FactoryCallError or ActionsEventType.ServiceRequestError)
								 {
									 Assert.IsNotNull(ctx.Exception);
								 }
								 else
								 {
									 Assert.IsNull(ctx.Exception);
								 }

								 Assert.AreEqual(expected: default, ctx.Argument);

								 if (type is ActionsEventType.FactoryCalled or ActionsEventType.ServiceRequested)
								 {
									 Assert.IsNotNull(ctx.Instance);
								 }
								 else
								 {
									 Assert.IsNull(ctx.Instance);
								 }

								 Assert.AreEqual(expected: 0, ctx.UserDataInt32);
								 Assert.IsNull(ctx.UserDataObject);
							 });

		var actions = new Mock<IServiceProviderActions>();
		actions.Setup(x => x.Event(It.IsAny<ActionsEventType>(), ref It.Ref<ActionsContext>.IsAny)).Returns(dataActions.Object);
		actions.Setup(x => x.RegisterServices(It.IsAny<int>())).Returns(dataActions.Object);

		var sc = new ServiceCollection();
		sc.AddForwarding<IServiceProviderActions>(_ => actions.Object);
		sc.AddType<ServiceProviderActionsTest>();
		var sp = sc.BuildProvider();

		// Act
		var rService = await sp.GetRequiredService<IServiceProviderActions>();
		var oService = await sp.GetService<IServiceProviderActions>();
		var rServiceSync = sp.GetRequiredServiceSync<IServiceProviderActions>();
		var oServiceSync = sp.GetServiceSync<IServiceProviderActions>();

		// Assert
		Assert.AreSame(rService, actions.Object);
		Assert.AreSame(oService, actions.Object);
		Assert.AreSame(rServiceSync, actions.Object);
		Assert.AreSame(oServiceSync, actions.Object);

		dataActions.Verify(x => x.Event(It.IsAny<ActionsEventType>(), ref It.Ref<DataActionsContext<IServiceProviderActions, ValueTuple>>.IsAny), Times.Exactly(16));
		dataActions.Verify(x => x.RegisterService(It.IsAny<ServiceEntry>()), Times.Exactly(2));
		dataActions.VerifyNoOtherCalls();
	}

	[UsedImplicitly]
	[ExcludeFromCodeCoverage]
	private class ServiceProviderDataActions : IServiceProviderDataActions
	{
	#region Interface IServiceProviderDataActions

		public void RegisterService(ServiceEntry serviceEntry) => throw new NotSupportedException();

		public void Event<T, TArg>(ActionsEventType type, ref DataActionsContext<T, TArg> context) => throw new NotSupportedException(context.Argument?.ToString());

	#endregion
	}
}