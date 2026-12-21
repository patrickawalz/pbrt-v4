@echo off
rem usage: run.bat path\to\pbrt.dll   (run from this folder; writes the .exr files here; times are printed by PowerShell)
set DLL=%1
if "%DLL%"=="" set DLL=pbrt.dll
if exist times.txt del times.txt
for %%c in (grey_thin grey_dense rgb_dense) do (
  powershell -NoProfile -Command "$t=Measure-Command { dotnet %DLL% --quiet --seed 777 grid_%%c_reference.pbrt }; 'grid_%%c_reference ' + $t.TotalSeconds | Add-Content times.txt"
  for %%e in (ratio raymarching pseriescmf pseriescumulative) do (
    powershell -NoProfile -Command "$t=Measure-Command { dotnet %DLL% --quiet --seed 5 grid_%%c_%%e.pbrt }; 'grid_%%c_%%e ' + $t.TotalSeconds | Add-Content times.txt"
  )
)
