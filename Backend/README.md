# Backend layout

This folder contains the backend projects and folders organized as:

- Persistence (Entities, Migrations, Configurations)
- BusinessLogic (CommandHandlers, QueryHandlers, Services, Mapping)
- Common (Attributes, Exceptions, Utilities)
- Common.Contracts (Dtos, Enums, Models)
- UserRegistrationsWizard.AppHost (AppHost.cs for Aspire)
- UserRegistrationsWizard.Server (Server project - API hosting)
- UserRegistrationsWizard.Service (Background/service project)
- UserRegistrationsWizard.Tests (backend tests)

Move or copy existing source files into the appropriate folders. The AppHost created here references the API and frontend projects for Aspire.
