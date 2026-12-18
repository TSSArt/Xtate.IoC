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

namespace Xtate.IoC;

public static class ServiceCollectionArg0Extensions
{
	extension(IServiceCollection services)
	{
		public bool IsRegistered<T>() => services.IsRegistered<T, Empty>();

		public void AddType<T>(Option option = Option.Default) where T : notnull => services.AddType<T, Empty>(option);

		public void AddTypeSync<T>(Option option = Option.Default) where T : notnull => services.AddTypeSync<T, Empty>(option);

		public DecoratorImplementation<T, Empty> AddDecorator<T>() where T : notnull => services.AddDecorator<T, Empty>();

		public DecoratorImplementation<T, Empty> AddDecoratorSync<T>() where T : notnull => services.AddDecoratorSync<T, Empty>();

		public ServiceImplementation<T, Empty> AddImplementation<T>(Option option = Option.Default) where T : notnull => services.AddImplementation<T, Empty>(option);

		public ServiceImplementation<T, Empty> AddImplementationSync<T>(Option option = Option.Default) where T : notnull => services.AddImplementationSync<T, Empty>(option);

		public void AddSharedType<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull => services.AddSharedType<T, Empty>(sharedWithin, option);

		public void AddSharedTypeSync<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull => services.AddSharedTypeSync<T, Empty>(sharedWithin, option);

		public DecoratorImplementation<T, Empty> AddSharedDecorator<T>(SharedWithin sharedWithin) where T : notnull => services.AddSharedDecorator<T, Empty>(sharedWithin);

		public DecoratorImplementation<T, Empty> AddSharedDecoratorSync<T>(SharedWithin sharedWithin) where T : notnull => services.AddSharedDecoratorSync<T, Empty>(sharedWithin);

		public ServiceImplementation<T, Empty> AddSharedImplementation<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull =>
			services.AddSharedImplementation<T, Empty>(sharedWithin, option);

		public ServiceImplementation<T, Empty> AddSharedImplementationSync<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull =>
			services.AddSharedImplementationSync<T, Empty>(sharedWithin, option);

		public void AddShared<T>(SharedWithin sharedWithin, Func<IServiceProvider, ValueTask<T>> factory, Option option = Option.Default) =>
			services.AddShared<T, Empty>(sharedWithin, (provider, _) => factory(provider), option);

		public void AddShared<T>(SharedWithin sharedWithin, Func<IServiceProvider, T> factory, Option option = Option.Default) =>
			services.AddShared<T, Empty>(sharedWithin, (provider, _) => factory(provider), option);

		public void AddSharedDecorator<T>(SharedWithin sharedWithin, Func<IServiceProvider, T, ValueTask<T>> factory) =>
			services.AddEntry(TypeKey.ServiceKey<T, Empty>(), sharedWithin.GetScope(), new Func<IServiceProvider, T, Empty, ValueTask<T>>((sp, decorated, _) => factory(sp, decorated)));

		public void AddSharedDecorator<T>(SharedWithin sharedWithin, Func<IServiceProvider, T, T> factory) =>
			services.AddEntry(TypeKey.ServiceKey<T, Empty>(), sharedWithin.GetScope(), new Func<IServiceProvider, T, Empty, T>((sp, decorated, _) => factory(sp, decorated)));

		public void AddTransient<T>(Func<IServiceProvider, ValueTask<T>> factory, Option option = Option.Default) => services.AddTransient<T, Empty>((provider, _) => factory(provider), option);

		public void AddTransient<T>(Func<IServiceProvider, T> factory, Option option = Option.Default) => services.AddTransient<T, Empty>((provider, _) => factory(provider), option);

		public void AddTransientDecorator<T>(Func<IServiceProvider, T, ValueTask<T>> factory) =>
			services.AddEntry(TypeKey.ServiceKey<T, Empty>(), InstanceScope.Transient, new Func<IServiceProvider, T, Empty, ValueTask<T>>((sp, decorated, _) => factory(sp, decorated)));

		public void AddTransientDecorator<T>(Func<IServiceProvider, T, T> factory) =>
			services.AddEntry(TypeKey.ServiceKey<T, Empty>(), InstanceScope.Transient, new Func<IServiceProvider, T, Empty, T>((sp, decorated, _) => factory(sp, decorated)));

		public void AddForwarding<T>(Func<IServiceProvider, ValueTask<T>> evaluator, Option option = Option.Default) => services.AddForwarding<T, Empty>((provider, _) => evaluator(provider), option);

		public void AddForwarding<T>(Func<IServiceProvider, T> evaluator, Option option = Option.Default) => services.AddForwarding<T, Empty>((provider, _) => evaluator(provider), option);

		public void AddConstant<T>(T value, Option option = Option.Default) => services.AddForwarding<T, Empty>((_, _) => value, option);

		public void AddConstant<T>(ValueTask<T> value, Option option = Option.Default)
		{
			option.Validate(Option.IfNotRegistered);

			var key = TypeKey.ServiceKey<T, Empty>();

			if (!option.Has(Option.IfNotRegistered) || !services.IsRegistered(key))
			{
				value = value.Preserve();

				services.AddEntry(key, InstanceScope.Forwarding, new Func<IServiceProvider, Empty, ValueTask<T>>([ExcludeFromCodeCoverage](_, _) => value));
			}
		}
	}
}