//! Handing memory that the library has freed back to the operating system.
//!
//! The library allocates through the `malloc` of the process that loads it. On Linux with glibc,
//! that keeps memory freed in the middle of its heaps for later allocations instead of returning
//! it, so after one large compilation the process stays at that compilation's peak even once the
//! cache is cleared and almost all of the memory is free again.

/// Returns the free memory of the process's glibc heaps to the operating system.
///
/// `malloc_trim(0)` releases every whole free page, at the top of each heap and in the middle of
/// it. It does not move live allocations, so memory that is fragmented between them stays.
///
/// It trims the heaps of the whole process, not only what this library allocated: that includes
/// the native memory of the host and of the vendored OpenSSL. It locks one arena at a time, so an
/// allocation on another thread that needs the arena being trimmed waits until it is done.
///
/// Does nothing on other targets: the problem was only observed with glibc.
pub(crate) fn release_free_memory() {
    #[cfg(all(target_os = "linux", target_env = "gnu"))]
    // SAFETY: `malloc_trim` takes no pointers and may be called from any thread at any time.
    unsafe {
        libc::malloc_trim(0);
    }
}
