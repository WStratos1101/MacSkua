/* © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. */

#include <dlfcn.h>
#include <errno.h>
#include <libgen.h>
#include <limits.h>
#include <mach/machine.h>
#include <mach-o/dyld.h>
#include <spawn.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/sysctl.h>
#include <unistd.h>

#ifndef MACSKUA_ENTRY_DLL
#define MACSKUA_ENTRY_DLL "MacSkua.dll"
#endif

extern char **environ;

typedef void *hostfxr_handle;

struct hostfxr_initialize_parameters {
    size_t size;
    const char *host_path;
    const char *dotnet_root;
};

typedef int32_t (*hostfxr_initialize_for_dotnet_command_line_fn)(
    int argc,
    const char **argv,
    const struct hostfxr_initialize_parameters *parameters,
    hostfxr_handle *host_context_handle);

typedef int32_t (*hostfxr_run_app_fn)(const hostfxr_handle host_context_handle);
typedef int32_t (*hostfxr_close_fn)(const hostfxr_handle host_context_handle);

static bool is_apple_silicon_hardware(void) {
    int arm64_cap = 0;
    size_t len = sizeof(arm64_cap);
    if (sysctlbyname("hw.optional.arm64", &arm64_cap, &len, NULL, 0) == 0) {
        return arm64_cap == 1;
    }

    int translated = 0;
    len = sizeof(translated);
    if (sysctlbyname("sysctl.proc_translated", &translated, &len, NULL, 0) == 0 && translated == 1) {
        return true;
    }

#if defined(__arm64__) || defined(__aarch64__)
    return true;
#else
    return false;
#endif
}

static char *resolve_executable_path(void) {
    uint32_t buf_size = PATH_MAX;
    char *raw_path = (char *)malloc(buf_size);
    if (!raw_path) {
        return NULL;
    }

    if (_NSGetExecutablePath(raw_path, &buf_size) != 0) {
        char *grown = (char *)realloc(raw_path, buf_size);
        if (!grown) {
            free(raw_path);
            return NULL;
        }
        raw_path = grown;
        if (_NSGetExecutablePath(raw_path, &buf_size) != 0) {
            free(raw_path);
            return NULL;
        }
    }

    char *resolved = realpath(raw_path, NULL);
    free(raw_path);
    return resolved;
}

static void maybe_reexec_preferred_arch(const char *exe_path, char *argv[]) {
    if (!is_apple_silicon_hardware()) {
        return;
    }

    char pid_str[32];
    snprintf(pid_str, sizeof(pid_str), "%d", (int)getpid());
    const char *reexec_pid = getenv("MACSKUA_ARCH_REEXEC_PID");
    if (reexec_pid != NULL && strcmp(reexec_pid, pid_str) == 0) {
        return;
    }

    const char *force_arch = getenv("MACSKUA_FORCE_ARCH");
    bool want_x64 = force_arch != NULL &&
                    (strcmp(force_arch, "x64") == 0 || strcmp(force_arch, "x86_64") == 0);

    cpu_type_t target_cpu = 0;
#if defined(__x86_64__)
    if (!want_x64) {
        target_cpu = CPU_TYPE_ARM64;
    }
#elif defined(__arm64__) || defined(__aarch64__)
    if (want_x64) {
        target_cpu = CPU_TYPE_X86_64;
    }
#endif

    if (target_cpu == 0) {
        return;
    }

    posix_spawnattr_t attr;
    if (posix_spawnattr_init(&attr) != 0) {
        return;
    }

    size_t ocount = 0;
    if (posix_spawnattr_setbinpref_np(&attr, 1, &target_cpu, &ocount) == 0 && ocount == 1 &&
        posix_spawnattr_setflags(&attr, POSIX_SPAWN_SETEXEC) == 0) {
        setenv("MACSKUA_ARCH_REEXEC_PID", pid_str, 1);
        posix_spawn(NULL, exe_path, NULL, &attr, argv, environ);
        unsetenv("MACSKUA_ARCH_REEXEC_PID");
    }

    posix_spawnattr_destroy(&attr);
}

int main(int argc, char *argv[]) {
    char *exe_path = resolve_executable_path();
    if (!exe_path) {
        fprintf(stderr, "[MacSkua Host] Failed to resolve executable path: %s\n", strerror(errno));
        return 1;
    }

    maybe_reexec_preferred_arch(exe_path, argv);

    char *dir_copy = strdup(exe_path);
    if (!dir_copy) {
        free(exe_path);
        return 1;
    }

    char *parent = dirname(dir_copy);
    char *macos_dir = parent ? strdup(parent) : NULL;
    free(dir_copy);
    if (!macos_dir) {
        free(exe_path);
        return 1;
    }

#if defined(__arm64__) || defined(__aarch64__)
    const char *slice_arch = "arm64";
#else
    const char *slice_arch = "x64";
#endif

    char slice_dir[PATH_MAX];
    char hostfxr_path[PATH_MAX];
    char entry_dll[PATH_MAX];
    char resources_dir[PATH_MAX];

    int n0 = snprintf(resources_dir, sizeof(resources_dir), "%s/../Resources", macos_dir);
    if (n0 <= 0 || (size_t)n0 >= sizeof(resources_dir)) {
        fprintf(stderr, "[MacSkua Host] Bundle path exceeds PATH_MAX.\n");
        free(macos_dir);
        free(exe_path);
        return 1;
    }

    char *resolved_resources = realpath(resources_dir, NULL);
    const char *effective_resources = resolved_resources ? resolved_resources : resources_dir;
    if (resolved_resources) {
        setenv("MACSKUA_BUNDLE_RESOURCES_DIR", resolved_resources, 1);
    }

    int n1 = snprintf(slice_dir, sizeof(slice_dir), "%s/runtime/%s", effective_resources, slice_arch);
    int n2 = snprintf(hostfxr_path, sizeof(hostfxr_path), "%s/libhostfxr.dylib", slice_dir);
    int n3 = snprintf(entry_dll, sizeof(entry_dll), "%s/%s", slice_dir, MACSKUA_ENTRY_DLL);
    free(resolved_resources);
    if (n1 <= 0 || (size_t)n1 >= sizeof(slice_dir) ||
        n2 <= 0 || (size_t)n2 >= sizeof(hostfxr_path) ||
        n3 <= 0 || (size_t)n3 >= sizeof(entry_dll)) {
        fprintf(stderr, "[MacSkua Host] Bundle path exceeds PATH_MAX.\n");
        free(macos_dir);
        free(exe_path);
        return 1;
    }

    if (access(hostfxr_path, R_OK) != 0 || access(entry_dll, R_OK) != 0) {
        n1 = snprintf(slice_dir, sizeof(slice_dir), "%s/%s", macos_dir, slice_arch);
        n2 = snprintf(hostfxr_path, sizeof(hostfxr_path), "%s/libhostfxr.dylib", slice_dir);
        n3 = snprintf(entry_dll, sizeof(entry_dll), "%s/%s", slice_dir, MACSKUA_ENTRY_DLL);
        if (n1 <= 0 || (size_t)n1 >= sizeof(slice_dir) ||
            n2 <= 0 || (size_t)n2 >= sizeof(hostfxr_path) ||
            n3 <= 0 || (size_t)n3 >= sizeof(entry_dll) ||
            access(hostfxr_path, R_OK) != 0 || access(entry_dll, R_OK) != 0) {
            fprintf(stderr, "[MacSkua Host] Missing runtime slice '%s' (hostfxr='%s', entry='%s').\n",
                    slice_arch, hostfxr_path, entry_dll);
            free(macos_dir);
            free(exe_path);
            return 127;
        }
    }

    setenv("MACSKUA_BUNDLE_MACOS_DIR", macos_dir, 1);
    setenv("MACSKUA_LAUNCH_ARCH", slice_arch, 1);

    void *fxr_lib = dlopen(hostfxr_path, RTLD_LAZY | RTLD_LOCAL);
    if (!fxr_lib) {
        fprintf(stderr, "[MacSkua Host] dlopen('%s') failed: %s\n", hostfxr_path, dlerror());
        free(macos_dir);
        free(exe_path);
        return 126;
    }

    union {
        void *ptr;
        hostfxr_initialize_for_dotnet_command_line_fn fn;
    } init_sym = { dlsym(fxr_lib, "hostfxr_initialize_for_dotnet_command_line") };

    union {
        void *ptr;
        hostfxr_run_app_fn fn;
    } run_sym = { dlsym(fxr_lib, "hostfxr_run_app") };

    union {
        void *ptr;
        hostfxr_close_fn fn;
    } close_sym = { dlsym(fxr_lib, "hostfxr_close") };

    if (!init_sym.ptr || !run_sym.ptr || !close_sym.ptr) {
        fprintf(stderr, "[MacSkua Host] Missing required hostfxr exports in '%s'.\n", hostfxr_path);
        dlclose(fxr_lib);
        free(macos_dir);
        free(exe_path);
        return 126;
    }

    size_t fxr_argc = (argc > 0) ? (size_t)argc : 1;
    const char **fxr_argv = (const char **)calloc(fxr_argc + 1, sizeof(const char *));
    if (!fxr_argv) {
        fprintf(stderr, "[MacSkua Host] Out of memory allocating hostfxr argv.\n");
        dlclose(fxr_lib);
        free(macos_dir);
        free(exe_path);
        return 1;
    }

    fxr_argv[0] = entry_dll;
    for (int i = 1; i < argc; i++) {
        fxr_argv[i] = argv[i];
    }
    fxr_argv[fxr_argc] = NULL;

    struct hostfxr_initialize_parameters params;
    params.size = sizeof(params);
    params.host_path = exe_path;
    params.dotnet_root = slice_dir;

    hostfxr_handle host_ctx = NULL;
    int32_t rc = init_sym.fn((int)fxr_argc, fxr_argv, &params, &host_ctx);
    if (rc != 0 || host_ctx == NULL) {
        fprintf(stderr, "[MacSkua Host] hostfxr_initialize_for_dotnet_command_line failed (rc=0x%x).\n", (unsigned int)rc);
        if (host_ctx != NULL) {
            close_sym.fn(host_ctx);
        }
        free(fxr_argv);
        dlclose(fxr_lib);
        free(macos_dir);
        free(exe_path);
        return (rc != 0) ? rc : 1;
    }

    int32_t app_rc = run_sym.fn(host_ctx);
    close_sym.fn(host_ctx);
    free(fxr_argv);
    dlclose(fxr_lib);
    free(macos_dir);
    free(exe_path);
    return app_rc;
}
