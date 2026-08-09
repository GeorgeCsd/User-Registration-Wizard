# cleanup-delete-old-projects.ps1
# Run from repository root. This script will remove RegistWizard.Api and RegistWizard.Data folders (anywhere in the tree)
# and delete common build outputs referencing them. Use with caution.

param()

$root = Get-Location
Write-Output "Workspace root: $root"

$targets = @('RegistWizard.Api','RegistWizard.Data')
$removed = @()

foreach($t in $targets){
	# Find directories named exactly $t anywhere under root
	$dirs = Get-ChildItem -Path $root -Recurse -Directory -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $t }
	foreach($d in $dirs){
		try{
			Write-Output "Removing directory: $($d.FullName)"
			Remove-Item -LiteralPath $d.FullName -Recurse -Force -ErrorAction Stop
			$removed += $d.FullName
		} catch {
			Write-Warning "Failed to remove $($d.FullName): $_"
		}
	}
	# Also try top-level
	$top = Join-Path $root $t
	if(Test-Path $top){
		try{
			Write-Output "Removing top-level: $top"
			Remove-Item -LiteralPath $top -Recurse -Force -ErrorAction Stop
			$removed += $top
		} catch {
			Write-Warning "Failed to remove $($top): $_"
		}
	}
}

# Remove leftover RegistWizard.Data artifacts (assemblies) from build outputs
$patterns = @('RegistWizard.Data.dll','RegistWizard.Data.pdb','RegistWizard.Data.runtimeconfig.json','RegistWizard.Data.deps.json')
foreach($p in $patterns){
	$files = Get-ChildItem -Path $root -Recurse -Filter $p -ErrorAction SilentlyContinue
	foreach($f in $files){
		try{
			Write-Output "Removing file: $($f.FullName)"
			Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop
			$removed += $f.FullName
		} catch {
			Write-Warning "Failed to remove $($f.FullName): $_"
		}
	}
}

# Optionally remove bin/obj folders left behind inside RegistWizard.Api/RegistWizard.Data
$binobj = Get-ChildItem -Path $root -Recurse -Directory -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -in @('bin','obj') }
foreach($d in $binobj){
	# only remove bin/obj that appear inside paths containing RegistWizard.Api or RegistWizard.Data
	if($d.FullName -match 'RegistWizard\.Api' -or $d.FullName -match 'RegistWizard\.Data'){
		try{
			Write-Output "Removing build output folder: $($d.FullName)"
			Remove-Item -LiteralPath $d.FullName -Recurse -Force -ErrorAction Stop
			$removed += $d.FullName
		} catch {
			Write-Warning "Failed to remove $($d.FullName): $_"
		}
	}
}

# Create .Aspire.slnx placeholder at repo root
$aspireFile = Join-Path $root '.Aspire.slnx'
if(-not (Test-Path $aspireFile)){
	Write-Output "Creating $aspireFile"
	$xml = @'
<?xml version="1.0" encoding="utf-8"?>
<AspireSolution></AspireSolution>
'@
	$xml | Out-File -FilePath $aspireFile -Encoding utf8
} else {
	Write-Output ".Aspire.slnx already exists"
}

Write-Output "Cleanup finished. Items removed: $($removed.Count)"
if($removed.Count -gt 0){
	$removed | ForEach-Object { Write-Output "  $_" }
}

Write-Output "Run 'dotnet restore' and rebuild your projects."