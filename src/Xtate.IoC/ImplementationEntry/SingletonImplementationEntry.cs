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

using System.Collections.Concurrent;
using System.Diagnostics;
using ValueTuple = System.ValueTuple;

namespace Xtate.IoC;

/// <summary>
///     Represents an entry for a singleton implementation in the IoC container. Instance owned by IoC.
/// </summary>
public class SingletonImplementationEntry : ImplementationEntry
{
	/// <summary>
	///     Keep the original registration across scope copies so that a singleton decorator and its inner service
	///     resolve their dependencies in the same scope, regardless of which scope requests the singleton first.
	/// </summary>
	private readonly SingletonImplementationEntry _ownerEntry;

	private readonly SingletonContainer _singletonContainer;

	/// <summary>
	///     Initializes a new instance of the <see cref="SingletonImplementationEntry" /> class.
	/// </summary>
	/// <param name="serviceProvider">The service provider.</param>
	/// <param name="factory">The factory delegate.</param>
	public SingletonImplementationEntry(ServiceProvider serviceProvider, Delegate factory) : base(serviceProvider, factory)
	{
		_singletonContainer = new SingletonContainer();
		_ownerEntry = this;
	}

	/// <summary>
	///     Initializes a new instance of the <see cref="SingletonImplementationEntry" /> class
	///     by copying the source entry.
	/// </summary>
	/// <param name="serviceProvider">The service provider.</param>
	/// <param name="sourceEntry">The source entry to copy.</param>
	protected SingletonImplementationEntry(ServiceProvider serviceProvider, SingletonImplementationEntry sourceEntry) : base(serviceProvider, sourceEntry)
	{
		_singletonContainer = sourceEntry._singletonContainer;
		_ownerEntry = sourceEntry._ownerEntry;
	}

	/// <inheritdoc />
	private protected override ImplementationEntry FactoryEntry => _ownerEntry;

	/// <summary>
	///     Creates a new instance of the <see cref="SingletonImplementationEntry" /> class.
	/// </summary>
	/// <param name="serviceProvider">The service provider.</param>
	/// <returns>A new instance of <see cref="SingletonImplementationEntry" />.</returns>
	public override ImplementationEntry CreateNew(ServiceProvider serviceProvider) => new SingletonImplementationEntry(serviceProvider, this);

	/// <summary>
	///     Creates a new instance of the <see cref="SingletonImplementationEntry" /> class with a factory delegate.
	/// </summary>
	/// <param name="serviceProvider">The service provider.</param>
	/// <param name="factory">The factory delegate.</param>
	/// <returns>A new instance of <see cref="SingletonImplementationEntry" />.</returns>
	public override ImplementationEntry CreateNew(ServiceProvider serviceProvider, Delegate factory) => new SingletonImplementationEntry(serviceProvider, factory);

	/// <inheritdoc />
	protected override T? GetCreatedService<T, TArg>(TArg argument) where T : default
	{
		// ReSharper disable once InconsistentlySynchronizedField
		var instance = _singletonContainer.Instance;
		var task = instance as Task<T?>;

		if (task is null && instance is ConcurrentDictionary<ValueTuple<TArg>, Task<T?>> dictionary)
		{
			dictionary.TryGetValue(ValueTuple.Create(argument), out task);
		}

		return task is { Status: TaskStatus.RanToCompletion } ? task.Result : default;
	}

	/// <summary>
	///     Executes the base factory delegate and returns the created instance.
	/// </summary>
	/// <typeparam name="T">The type of the instance.</typeparam>
	/// <typeparam name="TArg">The type of the argument.</typeparam>
	/// <param name="argument">The argument to pass to the factory delegate.</param>
	/// <returns>A task representing the asynchronous operation, with the created instance as the result.</returns>
	protected virtual ValueTask<T?> ExecuteFactoryBase<T, TArg>(TArg argument) => base.ExecuteFactory<T, TArg>(argument);

	/// <summary>
	///     Executes the factory delegate and returns the created instance, ensuring it is a singleton.
	/// </summary>
	/// <typeparam name="T">The type of the instance.</typeparam>
	/// <typeparam name="TArg">The type of the argument.</typeparam>
	/// <param name="argument">The argument to pass to the factory delegate.</param>
	/// <returns>A task representing the asynchronous operation, with the created instance as the result.</returns>
	protected override ValueTask<T?> ExecuteFactory<T, TArg>(TArg argument) where T : default
	{
		lock (_singletonContainer)
		{
			if (_singletonContainer.Instance is not Task<T?> task)
			{
				if (ArgumentType.TypeOf<TArg>().IsEmpty)
				{
					_singletonContainer.Instance = FailedTask<T>.Instance;

					try
					{
						_singletonContainer.Instance = task = ExecuteFactoryBase<T, TArg>(argument).AsTask();
					}
					catch
					{
						_singletonContainer.Instance = null;

						throw;
					}
				}
				else
				{
					task = ExecuteFactoryWithArg<T, TArg>(argument);
				}
			}

			return new ValueTask<T?>(task);
		}
	}

	/// <summary>
	///     Executes the factory delegate synchronously and returns the created instance.
	/// </summary>
	/// <typeparam name="T">The type of the instance.</typeparam>
	/// <typeparam name="TArg">The type of the argument.</typeparam>
	/// <param name="argument">The argument to pass to the factory delegate.</param>
	/// <returns>The created instance.</returns>
	protected override T? ExecuteFactorySync<T, TArg>(TArg argument) where T : default
	{
		EnsureSynchronousContext<T, TArg>();

		var valueTask = ExecuteFactory<T, TArg>(argument);

		Debug.Assert(valueTask.IsCompleted);

		return valueTask.Result;
	}

	/// <summary>
	///     Executes the factory delegate with an argument and returns the created instance.
	/// </summary>
	/// <typeparam name="T">The type of the instance.</typeparam>
	/// <typeparam name="TArg">The type of the argument.</typeparam>
	/// <param name="argument">The argument to pass to the factory delegate.</param>
	/// <returns>A task representing the asynchronous operation, with the created instance as the result.</returns>
	private Task<T?> ExecuteFactoryWithArg<T, TArg>(TArg argument)
	{
		if (_singletonContainer.Instance is not ConcurrentDictionary<ValueTuple<TArg>, Task<T?>> dictionary)
		{
			// Lookups can read other keys while the factory lock is held. Tuple keys allow null arguments.
			_singletonContainer.Instance = dictionary = new ConcurrentDictionary<ValueTuple<TArg>, Task<T?>>(concurrencyLevel: 1, capacity: 3);
		}

		var key = ValueTuple.Create(argument);

		if (!dictionary.TryGetValue(key, out var task))
		{
			dictionary[key] = FailedTask<T>.Instance;

			try
			{
				task = ExecuteFactoryBase<T, TArg>(argument).AsTask();
			}
			catch
			{
				dictionary.TryRemove(key, out _);

				throw;
			}

			dictionary[key] = task;
		}

		return task;
	}

	/// <summary>
	///     Container for holding the singleton instance.
	/// </summary>
	private sealed class SingletonContainer
	{
		public volatile object? Instance;
	}

	private static class FailedTask<T>
	{
		public static readonly Task<T?> Instance = Task.FromException<T?>(new DependencyInjectionException(Resources.Exception_RecursiveDependencyDetected));
	}
}