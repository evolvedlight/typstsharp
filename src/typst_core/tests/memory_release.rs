//! Proves that clearing the compilation cache hands memory back to the operating system, not only
//! to the allocator's free lists. A process that frees a gigabyte and still holds it is as
//! dead under a memory limit as one that leaks it.
//!
//! The cache is filled on one thread and cleared on another, the way a server does it: requests
//! are compiled on whichever thread picks them up, and the cache is cleared by whoever notices
//! that a large document went through. It is cleared once from a thread that has compiled before
//! and once from a new thread that never has, such as a timer's, because an allocator may only
//! give back what the calling thread itself has touched.
//!
//! This file is its own test binary and holds a single test on purpose: the cache and the
//! allocator are both process-wide, so a second test running in parallel would skew the numbers.
//!
//! Linux with glibc only: it reads the resident size from `/proc`, and glibc is the allocator that
//! kept the memory.
#![cfg(all(target_os = "linux", target_env = "gnu"))]

use std::ffi::{c_char, CString};
use std::sync::mpsc;
use std::thread;

use typst_core::{
    compile, create_compiler, evict_cache, free_compile_result, free_compiler, set_sys_inputs,
    Compiler,
};

/// The memory the process holds in physical memory, which is what a container limit counts.
fn resident_bytes() -> usize {
    let status = std::fs::read_to_string("/proc/self/status").unwrap();
    let kib: usize = status
        .lines()
        .find_map(|line| line.strip_prefix("VmRSS:"))
        .expect("VmRSS is missing from /proc/self/status")
        .trim()
        .trim_end_matches("kB")
        .trim()
        .parse()
        .unwrap();
    kib * 1024
}

/// A compiler that is handed to another thread. It is only ever used by one thread at a time.
struct SendCompiler(*mut Compiler);

// SAFETY: the compiler is used by the worker thread alone, until that thread has finished.
unsafe impl Send for SendCompiler {}

/// The thread that clears the cache.
#[derive(Clone, Copy, Debug)]
enum Evictor {
    /// The test's main thread, which compiled the warm-up.
    ThreadThatCompiled,
    /// A thread started for the eviction alone.
    NewThread,
}

/// Compiles on a worker thread with `sys.inputs.run` set to `run`, then clears the cache from
/// `evictor` while the worker is still alive, so that the memory it allocated is not simply
/// released with the thread. Returns the resident bytes the compilation added, measured after
/// compiling and after clearing the cache.
fn compile_then_evict(compiler: *mut Compiler, run: &str, evictor: Evictor) -> (usize, usize) {
    let inputs = CString::new(format!(r#"{{"run": "{run}"}}"#)).unwrap();
    assert!(
        unsafe { set_sys_inputs(compiler, inputs.as_ptr()) },
        "failed to set the inputs"
    );
    let before = resident_bytes();

    let (compiled_tx, compiled_rx) = mpsc::channel();
    let (finish_tx, finish_rx) = mpsc::channel::<()>();
    let worker_compiler = SendCompiler(compiler);
    let worker = thread::spawn(move || {
        let worker_compiler = worker_compiler;
        let result = unsafe {
            compile(
                worker_compiler.0,
                std::ptr::null(),
                96.0,
                0.0,
                std::ptr::null(),
            )
        };
        assert!(
            result.error_ptr.is_null(),
            "valid document failed to compile"
        );
        unsafe { free_compile_result(result) };
        compiled_tx.send(()).unwrap();
        finish_rx.recv().unwrap();
    });

    compiled_rx.recv().unwrap();
    let after_compile = resident_bytes().saturating_sub(before);

    let evicted = match evictor {
        Evictor::ThreadThatCompiled => evict_cache(),
        Evictor::NewThread => thread::spawn(|| evict_cache()).join().unwrap(),
    };
    assert!(evicted, "clearing the cache failed");
    let after_evict = resident_bytes().saturating_sub(before);

    finish_tx.send(()).unwrap();
    worker.join().unwrap();
    (after_compile, after_evict)
}

#[test]
fn clearing_the_cache_returns_the_memory_to_the_operating_system() {
    // Enough distinct content that the memoized layout dwarfs anything else a compilation keeps.
    // Every heading carries `sys.inputs.run`, so a compilation with a new value cannot reuse what
    // an earlier one cached, whether or not that was evicted.
    let source = "#set document(date: none)\n#let run = sys.inputs.at(\"run\")\n".to_owned()
        + &(0..200)
            .map(|page| format!("= Page {page} of run #run\n\n#lorem(300)\n\n#pagebreak()\n"))
            .collect::<String>();

    let root = CString::new(".").unwrap();
    let sys_inputs = CString::new(r#"{"run": "warm-up"}"#).unwrap();
    let compiler = unsafe {
        create_compiler(
            root.as_ptr(),
            std::ptr::null(),
            source.as_ptr(),
            source.len(),
            std::ptr::null::<*const c_char>(),
            0,
            std::ptr::null(),
            sys_inputs.as_ptr(),
            true,
            true,
        )
    };
    assert!(!compiler.is_null(), "failed to create compiler");

    // A first compilation loads the fonts and parses the source into the compiler's own world.
    // Those stay with the compiler, so they must not count towards what a compilation leaves.
    let warm_up = unsafe { compile(compiler, std::ptr::null(), 96.0, 0.0, std::ptr::null()) };
    assert!(
        warm_up.error_ptr.is_null(),
        "valid document failed to compile"
    );
    unsafe { free_compile_result(warm_up) };
    assert!(evict_cache(), "clearing the cache failed");

    for (run, evictor) in [
        ("first", Evictor::ThreadThatCompiled),
        ("second", Evictor::NewThread),
    ] {
        let (after_compile, after_evict) = compile_then_evict(compiler, run, evictor);
        eprintln!(
            "evicted on {evictor:?}: resident above the start of the run: {} KiB after compiling, \
             {} KiB after clearing the cache",
            after_compile / 1024,
            after_evict / 1024
        );
        assert!(
            after_compile > 16 * 1024 * 1024,
            "compiling 200 pages left only {after_compile} bytes resident, so this test proves nothing"
        );
        assert!(
            after_evict < after_compile / 4,
            "clearing the cache on {evictor:?} left {after_evict} of {after_compile} resident bytes \
             with the process"
        );
    }

    unsafe { free_compiler(compiler) };
}
