#include "Core/RuntimePCH.h"

#include <chrono>
#include <condition_variable>
#include <mutex>
#include <new>
#include <system_error>
#include <thread>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "JobSystem";

	// -------------------------------------------------------------------------
	// JobSystem::Impl
	// -------------------------------------------------------------------------
	// The whole threading state of the system. It lives in this file so the
	// public header names no threading primitive at all: a caller can submit and
	// wait, and cannot reach a mutex by accident.
	// -------------------------------------------------------------------------
	struct JobSystem::Impl
	{
		// One queued unit of work. This is what the ring buffers store; the
		// handle a Submit() handed out is not needed to RUN the job, so it is
		// not kept here - the counters below are what observability reads.
		struct QueuedJob
		{
			JobSystem::JobFunction pFunction = nullptr;
			void* pUserData = nullptr;
			const char* pDebugName = nullptr;
		};

		static constexpr uint32 k_nCapacity = JobSystem::k_nMaxQueuedJobCount;

		// -------- Queues (guarded by QueueMutex) --------
		std::mutex QueueMutex;
		std::condition_variable WorkerWakeCondition;
		std::condition_variable AllJobsDoneCondition;

		// FIFO ring buffer of worker jobs: Head is the next to run, Tail the
		// next free slot, Count the number of occupied slots.
		QueuedJob WorkerQueue[k_nCapacity] = {};
		uint32 nWorkerHead = 0;
		uint32 nWorkerTail = 0;
		uint32 nWorkerCount = 0;

		// FIFO ring buffer of main-thread jobs, drained only by PumpMainThread.
		QueuedJob MainQueue[k_nCapacity] = {};
		uint32 nMainHead = 0;
		uint32 nMainTail = 0;
		uint32 nMainCount = 0;

		// -------- Workers --------
		std::thread Workers[JobSystem::k_nMaxWorkerCount];
		uint32 nWorkerThreadCount = 0;
		std::thread::id MainThreadId;

		bool bShutdownRequested = false;
		bool bIsInitialized = false;

		// -------- Accounting --------
		// Pending counts EVERY submitted job that has not finished yet: queued
		// in either queue, or executing on a worker. It is what WaitForAll
		// waits on and what makes "no job is still running" a single number.
		uint32 nPendingJobCount = 0;
		uint64 uSubmittedJobCount = 0;
		uint64 uCompletedJobCount = 0;
		uint64 uNextJobHandle = 1;

		// One-shot reports, so a broken caller cannot turn a log into a flood.
		bool bHasReportedFullQueue = false;
		bool bHasReportedUninitialized = false;

		// Runs one job and settles the accounting.
		void ExecuteJob(const QueuedJob& job)
		{
			if (job.pFunction != nullptr)
			{
				// The engine's job functions are plain functions with no
				// exceptions (the runtime is built without them); the loop
				// therefore has nothing to catch and never unwinds.
				job.pFunction(job.pUserData);
			}

			{
				std::lock_guard<std::mutex> lock(QueueMutex);
				if (nPendingJobCount > 0)
				{
					--nPendingJobCount;
				}
				++uCompletedJobCount;
				if (nPendingJobCount == 0)
				{
					AllJobsDoneCondition.notify_all();
				}
			}
		}

		// The body of one worker thread: pop FIFO, run, repeat; exit when the
		// shutdown flag is set and the queue is empty (so a shutdown still runs
		// every job that was submitted).
		void WorkerLoop()
		{
			for (;;)
			{
				QueuedJob job;
				{
					std::unique_lock<std::mutex> lock(QueueMutex);
					WorkerWakeCondition.wait(lock, [this]()
					{
						return bShutdownRequested || nWorkerCount > 0;
					});

					if (bShutdownRequested && nWorkerCount == 0)
					{
						return;
					}

					job = WorkerQueue[nWorkerHead];
					nWorkerHead = (nWorkerHead + 1) % k_nCapacity;
					--nWorkerCount;
				}

				ExecuteJob(job);
			}
		}

		// Appends to the worker queue; caller holds QueueMutex.
		JobHandle PushWorkerJob(const QueuedJob& job)
		{
			if (nWorkerCount >= k_nCapacity)
			{
				if (!bHasReportedFullQueue)
				{
					bHasReportedFullQueue = true;
					LOG_WARNING(kLogTag,
						"The job queue is full ({} job(s) waiting); further submissions are refused until it drains.",
						k_nCapacity);
				}
				return k_nInvalidJobHandle;
			}

			WorkerQueue[nWorkerTail] = job;
			nWorkerTail = (nWorkerTail + 1) % k_nCapacity;
			++nWorkerCount;
			++nPendingJobCount;
			++uSubmittedJobCount;
			return uNextJobHandle++;
		}

		// Appends to the main-thread queue; caller holds QueueMutex.
		JobHandle PushMainThreadJob(const QueuedJob& job)
		{
			if (nMainCount >= k_nCapacity)
			{
				if (!bHasReportedFullQueue)
				{
					bHasReportedFullQueue = true;
					LOG_WARNING(kLogTag,
						"The main-thread job queue is full ({} job(s) waiting); further submissions are refused until it drains.",
						k_nCapacity);
				}
				return k_nInvalidJobHandle;
			}

			MainQueue[nMainTail] = job;
			nMainTail = (nMainTail + 1) % k_nCapacity;
			++nMainCount;
			++nPendingJobCount;
			++uSubmittedJobCount;
			return uNextJobHandle++;
		}
	};

	// -------------------------------------------------------------------------
	// Lifetime
	// -------------------------------------------------------------------------

	JobSystem::JobSystem() = default;

	JobSystem::~JobSystem()
	{
		Shutdown();
	}

	JobSystem& JobSystem::Get()
	{
		// The registry owns this service: it is created on first use and destroyed
		// explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<JobSystem>("JobSystem");
	}

	bool JobSystem::Initialize(uint32 uWorkerCount)
	{
		if (m_pImpl != nullptr && m_pImpl->bIsInitialized)
		{
			return true;
		}

		if (m_pImpl == nullptr)
		{
			// nothrow: a failed allocation is reported instead of thrown, so no
			// exception can leave this API.
			m_pImpl = new (std::nothrow) Impl();
			if (m_pImpl == nullptr)
			{
				VSP_RETURN_EMPTY(false, kLogTag, "Initialize: the job system's state could not be allocated.");
			}
		}

		Impl* pImpl = m_pImpl;
		pImpl->MainThreadId = std::this_thread::get_id();

		// 0 means "leave one core for the thread that runs frames".
		uint32 uRequestedWorkerCount = uWorkerCount;
		if (uRequestedWorkerCount == 0)
		{
			const uint32 uHardwareThreadCount = std::thread::hardware_concurrency();
			uRequestedWorkerCount = (uHardwareThreadCount > 1) ? (uHardwareThreadCount - 1) : 1;
		}
		if (uRequestedWorkerCount > k_nMaxWorkerCount)
		{
			uRequestedWorkerCount = k_nMaxWorkerCount;
		}
		if (uRequestedWorkerCount == 0)
		{
			uRequestedWorkerCount = 1;
		}

		// Start the workers. std::thread is the one standard facility of this
		// module that can throw (a thread that cannot be created), so it is caught
		// here and turned into the return value: the API never lets an exception
		// cross it.
		uint32 uStartedWorkerCount = 0;
		bool bThreadCreationFailed = false;
		for (; uStartedWorkerCount < uRequestedWorkerCount; ++uStartedWorkerCount)
		{
			try
			{
				pImpl->Workers[uStartedWorkerCount] = std::thread(&Impl::WorkerLoop, pImpl);
			}
			catch (const std::system_error& exception)
			{
				bThreadCreationFailed = true;
				LOG_ERROR(kLogTag, "Initialize: worker thread {} could not be started: {}.",
					uStartedWorkerCount, exception.what());
				break;
			}
		}

		if (uStartedWorkerCount == 0)
		{
			delete m_pImpl;
			m_pImpl = nullptr;
			VSP_RETURN_EMPTY(false, kLogTag, "Initialize: no worker thread could be started.");
		}

		pImpl->nWorkerThreadCount = uStartedWorkerCount;
		pImpl->bIsInitialized = true;

		if (bThreadCreationFailed)
		{
			LOG_WARNING(kLogTag, "Initialize: running with {} of the {} requested worker thread(s).",
				uStartedWorkerCount, uRequestedWorkerCount);
		}

		LOG_INFO(kLogTag, "Job system ready with {} worker thread(s).", uStartedWorkerCount);
		return true;
	}

	void JobSystem::Shutdown()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}

		Impl* pImpl = m_pImpl;

		// Joining from another thread (or from a worker itself) would deadlock the
		// process. The contract is that the frame thread owns the lifetime; when a
		// different thread disposes the service anyway, the workers are told to
		// stop and DETACHED instead of joined, and their state is intentionally
		// left alive for them until the process ends - a leak at exit is a better
		// failure than std::terminate() from a joinable thread's destructor.
		if (std::this_thread::get_id() != pImpl->MainThreadId)
		{
			LOG_ERROR(kLogTag,
				"Shutdown: called from a thread other than the one that initialized the job system; workers are detached.");

			{
				std::lock_guard<std::mutex> lock(pImpl->QueueMutex);
				pImpl->bIsInitialized = false;
				pImpl->bShutdownRequested = true;
			}
			pImpl->WorkerWakeCondition.notify_all();

			for (uint32 uWorkerIndex = 0; uWorkerIndex < pImpl->nWorkerThreadCount; ++uWorkerIndex)
			{
				if (pImpl->Workers[uWorkerIndex].joinable())
				{
					pImpl->Workers[uWorkerIndex].detach();
				}
			}

			// Deliberately not deleted: the detached workers still read it.
			return;
		}

		// Run everything that was already submitted before stopping the workers.
		WaitForAll();

		{
			std::lock_guard<std::mutex> lock(pImpl->QueueMutex);
			pImpl->bIsInitialized = false;
			pImpl->bShutdownRequested = true;
		}
		pImpl->WorkerWakeCondition.notify_all();

		for (uint32 uWorkerIndex = 0; uWorkerIndex < pImpl->nWorkerThreadCount; ++uWorkerIndex)
		{
			if (pImpl->Workers[uWorkerIndex].joinable())
			{
				pImpl->Workers[uWorkerIndex].join();
			}
		}

		const uint64 uCompletedJobCount = pImpl->uCompletedJobCount;
		delete m_pImpl;
		m_pImpl = nullptr;

		LOG_INFO(kLogTag, "Job system shut down after {} completed job(s).", uCompletedJobCount);
	}

	bool JobSystem::IsInitialized() const
	{
		return (m_pImpl != nullptr) && m_pImpl->bIsInitialized;
	}

	// -------------------------------------------------------------------------
	// Submission
	// -------------------------------------------------------------------------

	JobHandle JobSystem::Submit(JobFunction pFunction, void* pUserData, const char* pDebugName)
	{
		if (m_pImpl == nullptr || !m_pImpl->bIsInitialized)
		{
			if (m_pImpl == nullptr || !m_pImpl->bHasReportedUninitialized)
			{
				LOG_ERROR(kLogTag, "Submit: the job system is not initialized.");
				if (m_pImpl != nullptr)
				{
					m_pImpl->bHasReportedUninitialized = true;
				}
			}
			return k_nInvalidJobHandle;
		}
		if (pFunction == nullptr)
		{
			LOG_ERROR(kLogTag, "Submit: the job function is null.");
			return k_nInvalidJobHandle;
		}

		Impl::QueuedJob job;
		job.pFunction = pFunction;
		job.pUserData = pUserData;
		job.pDebugName = pDebugName;

		JobHandle uJobHandle = k_nInvalidJobHandle;
		{
			std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
			uJobHandle = m_pImpl->PushWorkerJob(job);
		}
		if (uJobHandle != k_nInvalidJobHandle)
		{
			m_pImpl->WorkerWakeCondition.notify_one();
		}
		return uJobHandle;
	}

	JobHandle JobSystem::SubmitMainThread(JobFunction pFunction, void* pUserData, const char* pDebugName)
	{
		if (m_pImpl == nullptr || !m_pImpl->bIsInitialized)
		{
			LOG_ERROR(kLogTag, "SubmitMainThread: the job system is not initialized.");
			return k_nInvalidJobHandle;
		}
		if (pFunction == nullptr)
		{
			LOG_ERROR(kLogTag, "SubmitMainThread: the job function is null.");
			return k_nInvalidJobHandle;
		}

		Impl::QueuedJob job;
		job.pFunction = pFunction;
		job.pUserData = pUserData;
		job.pDebugName = pDebugName;

		std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
		return m_pImpl->PushMainThreadJob(job);
	}

	// -------------------------------------------------------------------------
	// Execution
	// -------------------------------------------------------------------------

	uint32 JobSystem::PumpMainThread(uint32 uMaxJobCount)
	{
		if (m_pImpl == nullptr || uMaxJobCount == 0)
		{
			return 0;
		}

		uint32 uExecutedJobCount = 0;
		while (uExecutedJobCount < uMaxJobCount)
		{
			Impl::QueuedJob job;
			{
				std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
				if (m_pImpl->nMainCount == 0)
				{
					break;
				}
				job = m_pImpl->MainQueue[m_pImpl->nMainHead];
				m_pImpl->nMainHead = (m_pImpl->nMainHead + 1) % Impl::k_nCapacity;
				--m_pImpl->nMainCount;
			}

			m_pImpl->ExecuteJob(job);
			++uExecutedJobCount;
		}
		return uExecutedJobCount;
	}

	void JobSystem::WaitForAll()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}

		Impl* pImpl = m_pImpl;
		if (std::this_thread::get_id() == pImpl->MainThreadId)
		{
			// The wait must not be a deadlock when a main-thread job is still
			// queued: pump, then wait a short interval, and pump again. The
			// interval only gates how quickly a main-thread job submitted after
			// this call is noticed; it is not a busy wait.
			for (;;)
			{
				PumpMainThread(k_nMaxQueuedJobCount);

				std::unique_lock<std::mutex> lock(pImpl->QueueMutex);
				if (pImpl->nPendingJobCount == 0)
				{
					return;
				}
				pImpl->AllJobsDoneCondition.wait_for(lock, std::chrono::milliseconds(1));
			}
		}

		std::unique_lock<std::mutex> lock(pImpl->QueueMutex);
		pImpl->AllJobsDoneCondition.wait(lock, [pImpl]()
		{
			return pImpl->nPendingJobCount == 0;
		});
	}

	// -------------------------------------------------------------------------
	// Observers
	// -------------------------------------------------------------------------

	uint32 JobSystem::GetWorkerCount() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->nWorkerThreadCount : 0;
	}

	uint32 JobSystem::GetPendingJobCount() const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
		return m_pImpl->nPendingJobCount;
	}

	uint64 JobSystem::GetCompletedJobCount() const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
		return m_pImpl->uCompletedJobCount;
	}

	uint64 JobSystem::GetSubmittedJobCount() const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		std::lock_guard<std::mutex> lock(m_pImpl->QueueMutex);
		return m_pImpl->uSubmittedJobCount;
	}
}
