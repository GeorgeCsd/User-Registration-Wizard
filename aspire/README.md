# Aspire AppHost

This folder contains an AppHost.cs that models the distributed application using Aspire (https://aspire.dev/).

Prerequisites
- Install Aspire CLI: on Windows run `irm https://aspire.dev/install.ps1 | iex`

Usage
- From this folder run `aspire up` (requires the Aspire CLI and that your API and frontend projects are present in the repository)

Notes
- The AppHost code is a source-of-truth for how services connect. Aspire CLI will read it to start containers and wire references.
