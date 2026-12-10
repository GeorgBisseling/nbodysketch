This is inspired by the fine material about simulating dense stellar
clusters as presented here: 

https://jun-makino.sakura.ne.jp/artcompsci/acs/kali/introduction.html
https://jun-makino.sakura.ne.jp/artcompsci/acs/kali/development.html

As of this writing these integrators are implemented:
Forward Euler,
Leapfrog,
Runge Kutta (2. and 4. order),
Haruo Yoshida (6. and 8. order),
Multistep (2. order, 4. order, 4. order predictor corrector, 6. order, 8. order).

Plan is to suggest this project as a tutorial series for interested
programmer-wanna-bees.

Visual Studio Express 2012 and C# were chosen to support a wide
audience without having to introduce everybody to linux.

Some candy like graphical output shall definitely be added.
Currently there is a primitive WPF-Based 2D-Player.

Later on it may be explored if the performance critical parts could
be: parallelized, implemented in C++, OpenCL or CUDA and what not.

Usage of the single modern (2026) build, nbodysketch.exe:

  nbodysketch                     compute headless, results to %TEMP%\data.txt
  nbodysketch -n N -t tMax -d dt -e eps -s ring|two|eight|collapse -i integrator -o file
  nbodysketch --show              compute and watch a live window while computing
  nbodysketch --play [file]       replay a stored simulation in a window

integrators for -i (default leapfrog): euler, leapfrog, rk2, rk4, yo4,
yo6, yo8, ms2, ms4, ms4pc, ms6, ms8 — in --show mode the same list is a
menu in the window, and the "Neu starten" button restarts the run.

--show and --play need the WindowsDesktop runtime (WPF); the headless
computation is unchanged from the original console behaviour.

