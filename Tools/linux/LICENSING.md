# BandForecast licensing

The MIT licence in `LICENSE` covers the original BandForecast application code, tests, build tools and accompanying original documentation. Include the licence and copyright notice with copies or substantial portions.

## Branding

Tartanleaf and RadioBook names, logos, artwork and icons are outside the MIT grant. This includes `Desktop/Tartanleaf.png`, `Desktop/BandForecast.ico` and artwork reproduced in screenshots or mockups. No trademark rights or endorsement are granted. Obtain separate permission to use the branding. To build without it, omit both image files before compiling and leave out branded materials.

## Other materials

See `Notices/Credits.txt` in the extracted application. Distribute the entire Notices directory with the application, including the native component terms. GeoNames data and its attribution remain separate from the MIT grant. Access to optional online services is subject to each provider’s conditions.

Third-party software and geographical data retain their own terms. Keep the applicable notices in the Notices directory. The application licence does not grant rights to external services, reception reports, VOACAPL, its data files, RadioBook reference cases or other third-party material.

## Linux prediction engine

BandForecast runs [VOACAPL 0.7.7](https://github.com/jawatson/voacapl/tree/c12a98b) as a separate program. The build excludes the DST converters. Keep the entire model folder, including LICENSE, AUTHORS, COPYING and NOTICE-NTIA.txt. The 13 scientific tables are excluded. Users can review the NTIA notice before choosing whether to download them.

### Code linked into model/voacapl

Ubuntu GNU Fortran 13.3.0 compiled this executable. The linker selected 40 members of libgfortran.a, 11 of libgcc.a and two of libgcc_eh.a. The following counts describe those same 53 members by licence.

| Members | Terms and files in model/ |
| --- | --- |
| 36 | Fortran runtime, GCC support and unwind code under GPL version 3 or later with GCC Runtime Library Exception 3.1. See COPYING3, COPYING.RUNTIME and gcc-13-copyright.txt. The independent engine was built from source using the GNU toolchain. The exception applies to eligible compilations. |
| 10 | libbacktrace units under three-clause BSD terms. Keep the copyright notices, conditions and disclaimer in GNU-supplement.txt and libbacktrace.txt. No endorsement is implied. |
| 7 | soft-fp units under LGPL version 2.1 or later with express additional permission to link and distribute combinations. See LGPL-2.1 and the individual notices in GNU-supplement.txt. |

In the extracted application, see `model/archive-members.txt` for the linker list, `model/GNU-objects.csv` for source hashes and `model/GNU-supplement.txt` for the additional notices.

The system provides glibc. See libc6-copyright.txt and LGPL-2.1 in model/. No standalone GCC runtime archives or libquadmath are included in this Linux package. The linking permissions above apply to the indicated code only. Review the actual objects and terms again if changing the toolchain or distributing runtime components separately.
