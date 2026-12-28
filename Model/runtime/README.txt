BandForecast experimental Windows model runtime

This folder includes VOACAPL 0.7.7. The scientific tables are obtained separately.
The model uses GCC libquadmath (Free Software Foundation and contributors)
under GNU LGPL 2.1. See COPYING.LIB for the terms and warranty disclaimer.
The DLL can be replaced with an interface-compatible version. Users may
modify the combined work for their own use and reverse engineer it to
debug their modifications. No fee or activation is required.

Complete corresponding library sources and build instructions are in
quadmath-source.zip. Extract it, put WinLibs GCC 16.2.0 x64 UCRT POSIX
SEH r3 on PATH and run python build_quadmath.py output with Python 3.12+
in the extracted folder. Use a new output directory. No project files
or downloads are required by the script. Source files are unmodified
from gcc-16.2.0.tar.xz. The supplied build script generates the Windows
configuration. See individual source headers for additional credits.

Close BandForecast. Keep both supplied DLLs beside the experimental
voacapl.exe in the model folder. To replace libquadmath
copy your trusted output/libquadmath-0.dll over that DLL while closed.
The inventory describes the supplied files only. A compatible replacement
will have a different hash. Keep the original DLL for rollback.

GCC libgfortran and libgcc runtime objects use the GCC Runtime Library
Exception where granted. See COPYING3, COPYING.RUNTIME, libbacktrace.txt
and the MinGW-w64, component and winpthreads notices. Retain all notices
and the source ZIP with these DLLs. The application MIT licence does not
replace these licences. Predictions remain experimental.
