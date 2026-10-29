#pragma once

#include <cstdint>

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// JobHandle
	// -------------------------------------------------------------------------
	// A handle addresses one submitted job. 0 never addresses a live job: every
	// Submit() hands out a fresh, never-reused value, so a stale handle simply
	// stops matching instead of addressing a newer job that recycled its slot.
	// -------------------------------------------------------------------------
	using JobHandle = uint64;

	static constexpr JobHandle k_nInvalidJobHandle = 0;

	// -------------------------------------------------------------------------
	// JobSystem
	// -------------------------------------------------------------------------
	// The engine's small CPU job system. It owns a fixed pool of worker threads
	// (std::thread) and one main-thread queue:
	//
	//   * Submit()            - queue a job for ANY worker thread. The queue is
	//                           FIFO, so a sequence of jobs is handed out in the
	//                           order it was submitted (which is what makes a
	//                           dependency-free bake reproducible).
	//   * SubmitMainThread()  - queue a job that must run on the thread that
	//                           calls PumpMainThread(). It is what "the job and
	//                           the frame must not race" is expressed as: the
	//                           mutation is queued and the frame's own pump
	//                           applies it, instead of a worker touching scene
	//                           state.
	//   * PumpMainThread()    - run queued main-thread jobs, called once a frame
	//                           by the engine's main loop.
	//   * WaitForAll()        - block until every queued/in-flight job finished.
	//                           It pumps the main-thread queue while it waits,
	//                           so a main-thread job submitted before the wait
	//                           cannot deadlock the wait.
	//
	// DETERMINISM is deliberate and bounded: the queues are fixed-capacity ring
	// buffers (no per-submit allocation, no lock-free heuristics), jobs execute
	// FIFO, and the main-thread queue is only ever drained by PumpMainThread().
	// A system that needs jobs in a specific order submits them in that order
	// and waits, or chains them through main-thread jobs.
	//
	// THREADING CONTRACT: Initialize/Shutdown/PumpMainThread/WaitForAll are
	// main-thread calls. Submit()/SubmitMainThread() may be called from any
	// thread. A job function must not throw (the engine does not use
	// exceptions); the system catches nothing, because there is nothing to
	// catch. No API here throws: the queues are fixed, thread creation failure
	// is reported by Initialize() returning false after the reason is logged.
	// -------------------------------------------------------------------------
	class RUNTIME_API JobSystem
	{
	public:
		// A unit of work: a plain function pointer plus the caller's data.
		using JobFunction = void (*)(void* pUserData);

		// The most worker threads this process starts. The engine is a game
		// engine on a desktop, not a scheduler for a 128-core server.
		static constexpr uint32 k_nMaxWorkerCount = 16;

		// Fixed queue capacity, per queue. Submitting into a full queue is
		// reported (once per frame of logging, through the log) and the submit
		// fails; a caller that must not lose work waits first.
		static constexpr uint32 k_nMaxQueuedJobCount = 4096;

		// The process-wide job system (owned by Core/EngineServices.h).
		static JobSystem& Get();

		// -------- Lifetime --------
		// Starts uWorkerCount worker threads (0 = hardware concurrency - 1,
		// clamped to [1, k_nMaxWorkerCount]). Idempotent: calling it while the
		// system already runs returns true without starting more threads.
		// Returns false (after logging) when thread creation fails.
		bool Initialize(uint32 uWorkerCount = 0);

		// Runs every outstanding job (pumping the main-thread queue), joins the
		// workers and releases them. Safe to call when not initialized.
		void Shutdown();

		bool IsInitialized() const;

		// -------- Submission --------
		// Queue a job for a worker thread. Returns the job handle, or
		// k_nInvalidJobHandle when the queue is full (the reason is logged).
		JobHandle Submit(JobFunction pFunction, void* pUserData, const char* pDebugName = nullptr);

		// Queue a job for the thread that runs PumpMainThread().
		JobHandle SubmitMainThread(JobFunction pFunction, void* pUserData, const char* pDebugName = nullptr);

		// -------- Execution --------
		// Runs up to uMaxJobCount queued main-thread jobs in FIFO order and
		// returns how many ran. Called once a frame by the engine loop.
		uint32 PumpMainThread(uint32 uMaxJobCount = 64);

		// Blocks until every submitted job finished, pumping the main-thread
		// queue while it waits (so this can be called from the main thread).
		void WaitForAll();

		// -------- Observers --------
		// Worker threads currently running (0 before Initialize).
		uint32 GetWorkerCount() const;

		// Jobs submitted but not finished yet: queued in either queue, or
		// executing on a worker.
		uint32 GetPendingJobCount() const;

		// Jobs that have finished executing since Initialize().
		uint64 GetCompletedJobCount() const;

		// Jobs submitted since Initialize().
		uint64 GetSubmittedJobCount() const;

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct and destroy it.
		friend class EngineServices;

		JobSystem();
		~JobSystem();

		JobSystem(const JobSystem&) = delete;
		JobSystem& operator=(const JobSystem&) = delete;

		// The state lives in the implementation file: the public header names no
		// threading primitive, so a caller cannot accidentally reach one.
		struct Impl;
		Impl* m_pImpl = nullptr;
	};
}
