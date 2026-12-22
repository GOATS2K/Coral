The AppImage runtime

Coral's Linux package is an AppImage. Its first part is the AppImage type 2 runtime, release 20251108 of
https://github.com/AppImage/type2-runtime (src/runtime/runtime.c at that tag). It mounts the package with FUSE, or
extracts it with --appimage-extract-and-run, and starts Coral. It is linked statically with the libraries below. The
full license text of each is in this folder, from the version the runtime was built with (the versions come from the
runtime's build scripts at that tag, the version strings in the runtime file, and Alpine Linux 3.21, which it was
built on).

| Part | Version | License | File |
|---|---|---|---|
| type2-runtime | 20251108 | MIT, Copyright (c) 2004-23 probonopd | type2-runtime-LICENSE.txt |
| libfuse (lib/) | 3.15.0 | LGPL 2.1, Copyright (C) 2001-2007 Miklos Szeredi and the libfuse contributors | libfuse-LGPL-2.1.txt, libfuse-LICENSE.txt |
| squashfuse | 0.5.2 | BSD 2-Clause, Copyright (c) 2012 Dave Vasilevsky | squashfuse-LICENSE.txt |
| zstd | 1.5.6 | BSD 3-Clause, Copyright (c) Meta Platforms, Inc. and affiliates | zstd-LICENSE.txt |
| zlib | 1.3.1 | zlib, Copyright (C) 1995-2024 Jean-loup Gailly and Mark Adler | zlib-LICENSE.txt |
| mimalloc | 2.1.7 | MIT, Copyright (c) 2018-2021 Microsoft Corporation, Daan Leijen | mimalloc-LICENSE.txt |
| musl libc | 1.2.5 | MIT, Copyright © 2005-2020 Rich Felker, et al. | musl-COPYRIGHT.txt |

The sources: https://github.com/AppImage/type2-runtime/tree/20251108 (its scripts/common/install-dependencies.sh
downloads libfuse 3.15.0 and squashfuse 0.5.2 and checks their SHA-256, and applies patches/libfuse/mount.c.diff to
libfuse), https://github.com/libfuse/libfuse/releases/tag/fuse-3.15.0, https://github.com/vasi/squashfuse/tree/0.5.2,
and Alpine 3.21's zstd, zlib, mimalloc2 and musl packages (https://gitlab.alpinelinux.org/alpine/aports/-/tree/3.21-stable).
