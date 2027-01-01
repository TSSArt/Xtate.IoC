// Copyright © 2019-2027 Sergii Artemenko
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
using System.Runtime.InteropServices;

namespace Xtate.IoC;

/// <summary>
///     Provides a concurrent container of weak references to objects,
///     allowing instances to be added and later retrieved if they are still alive,
///     while automatically reclaiming and reusing <see cref="GCHandle" /> resources.
/// </summary>
/// <remarks>
///     The set keeps the weak handles of its instances in one queue and the reclaimed handles in another one for
///     reuse. There is no timer: the finalizer of a single <see cref="Cleaner" /> compacts the set after each garbage
///     collection and registers itself for the next one while the set is in use. The owner must serialize disposal
///     against additions and retrieval; inner queue concurrency does not protect the lifetime of the set's
///     synchronization and handle resources. <see cref="ObjectsBin" /> supplies that boundary.
/// </remarks>
internal sealed class WeakReferenceSet : IDisposable
{
	/// <summary>
	///     Pool of <see cref="GCHandle" /> instances available for reuse.
	/// </summary>
	private readonly ConcurrentQueue<WeakGCHandle<object>> _freeHandles = [];

	/// <summary>
	///     Weak handles currently holding targets.
	/// </summary>
	private readonly ConcurrentQueue<WeakGCHandle<object>> _handles = [];

	/// <summary>
	///     Lets a retrieval that finds the queue empty wait for a handle the compaction holds at this moment.
	/// </summary>
	private readonly ReaderWriterLockSlim _lock = new();

	/// <summary>
	///     Not zero once the handles are freed.
	/// </summary>
	private int _disposed;

	/// <summary>
	///     Initializes a new instance of the <see cref="WeakReferenceSet" /> class.
	/// </summary>
	/// <remarks>
	///     Nobody refers to the <see cref="Cleaner" />, so its finalizer runs after the next garbage collection.
	/// </remarks>
	public WeakReferenceSet() => _ = new Cleaner(this);

	private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

#region Interface IDisposable

	/// <summary>
	///     Releases all resources used by the set, freeing handles and suppressing finalization.
	/// </summary>
	/// <remarks>
	///     This method frees both active and reclaimed <see cref="GCHandle" /> instances and suppresses the finalizer
	///     to avoid double-free. It is safe to call multiple times.
	/// </remarks>
	public void Dispose()
	{
		FreeHandles();

		GC.SuppressFinalize(this);
	}

#endregion

	/// <summary>
	///     Adds an instance to the set using a weak reference.
	/// </summary>
	/// <param name="instance">The object instance to store.</param>
	/// <remarks>
	///     The object is stored via a <see cref="GCHandleType.Weak" /> handle. If a recycled handle is available,
	///     it is reused to reduce allocations.
	/// </remarks>
	public void Add(object instance)
	{
		if (_freeHandles.TryDequeue(out var handle))
		{
			handle.SetTarget(instance);
		}
		else
		{
			handle = new WeakGCHandle<object>(instance);
		}

		_handles.Enqueue(handle);

		CleanAndThrowIfDisposed();
	}

	private void CleanAndThrowIfDisposed()
	{
		if (IsDisposed)
		{
			while (TryDequeueSafe(out var handle))
			{
				handle.Dispose();
			}

			ObjectDisposedException.ThrowIf(condition: true, this);
		}
	}

	private bool TryDequeueSafe(out WeakGCHandle<object> handle)
	{
		if (_handles.TryDequeue(out handle))
		{
			return true;
		}

		try
		{
			_lock.EnterReadLock();

			return _handles.TryDequeue(out handle);
		}
		finally
		{
			_lock.ExitReadLock();
		}
	}

	/// <summary>
	///     Attempts to retrieve a live instance from the set.
	/// </summary>
	/// <param name="instance">When this method returns <c>true</c>, contains a live object instance; otherwise <c>null</c>.</param>
	/// <returns><c>true</c> if a live instance was found; otherwise, <c>false</c>.</returns>
	/// <remarks>
	///     Retrieval scans the queue and reclaims collected entries into the free pool for reuse.
	/// </remarks>
	public bool TryTake([NotNullWhen(true)] out object? instance)
	{
		while (TryDequeueSafe(out var handle))
		{
			if (handle.TryGetTarget(out instance))
			{
				handle.SetTarget(null!);

				Reclaim(handle);

				return true;
			}

			Reclaim(handle);
		}

		instance = null;

		return false;
	}

	/// <summary>
	///     Frees the reclaimed handles of the previous cycle and moves the handles of collected targets to the free pool.
	/// </summary>
	/// <returns><see langword="false" /> if the set is disposed and needs no further cleaning.</returns>
	private bool Clean()
	{
		FreeReclaimedHandles();

		if (IsDisposed)
		{
			return false;
		}

		for (var count = _handles.Count; count > 0; count --)
		{
			WeakGCHandle<object> handle;

			try
			{
				_lock.EnterWriteLock();

				if (!_handles.TryDequeue(out handle))
				{
					break;
				}

				if (handle.TryGetTarget(out _))
				{
					_handles.Enqueue(handle);

					continue;
				}
			}
			finally
			{
				_lock.ExitWriteLock();
			}

			Reclaim(handle);
		}

		return !IsDisposed;
	}

	/// <summary>
	///     Returns a handle to the free pool. The disposal may have emptied the pool before: then the handle is freed.
	/// </summary>
	private void Reclaim(WeakGCHandle<object> handle)
	{
		_freeHandles.Enqueue(handle);

		if (IsDisposed)
		{
			FreeReclaimedHandles();
		}
	}

	private void FreeReclaimedHandles()
	{
		while (_freeHandles.TryDequeue(out var handle))
		{
			handle.Dispose();
		}
	}

	/// <summary>
	///     Frees all allocated handles in both the free pool and the active queue.
	/// </summary>
	/// <remarks>
	///     This method is used by <see cref="Dispose" /> and the finalizer to ensure no <see cref="GCHandle" /> instances
	///     remain allocated. It is safe to call multiple times.
	/// </remarks>
	private void FreeHandles()
	{
		if (Interlocked.Exchange(ref _disposed, value: 1) != 0)
		{
			return;
		}

		FreeReclaimedHandles();

		while (TryDequeueSafe(out var handle))
		{
			handle.Dispose();
		}
	}

	/// <summary>
	///     Finalizer that ensures all handles are freed.
	/// </summary>
	~WeakReferenceSet() => FreeHandles();

	/// <summary>
	///     Nobody refers to it, so its finalizer runs after a garbage collection, and it registers itself for the next one
	///     while the set is in use.
	/// </summary>
	private sealed class Cleaner(WeakReferenceSet set)
	{
		// A short weak handle: it is cleared before the finalizer of the set runs, so a set being finalized is not cleaned.
		private GCHandle _set = GCHandle.Alloc(set, GCHandleType.Weak);

		~Cleaner()
		{
			if (_set.Target is WeakReferenceSet set && set.Clean() && !Environment.HasShutdownStarted)
			{
				GC.ReRegisterForFinalize(this);
			}
			else
			{
				_set.Free();
			}
		}
	}
}
