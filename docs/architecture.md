# Architecture de MiniBank

## Périmètre et limites de vérification

Cette description reflète les projets, références, routes et composants présents dans le dépôt. Elle ne présume pas du comportement d'environnements ou de services externes non définis par le code.

## Projets et responsabilités

| Projet | Responsabilité constatée |
|---|---|
| `MiniBank.AppHost` | Déclare les applications MiniBank à exécuter avec Aspire, leurs références de services et l'ordre d'attente de la Gateway. |
| `MiniBank.ServiceDefaults` | Fournit les réglages partagés invoqués par les applications : découverte de services, résilience HTTP, Problem Details, vérifications de santé et instrumentation OpenTelemetry. |
| `MiniBank.Gateway` | Configure YARP pour router les API vers les services et le reste des chemins vers le frontend. |
| `MiniBank.Web.Legacy` | Sert le frontend statique depuis `wwwroot` avec les middlewares de fichiers par défaut et de fichiers statiques. |
| `MiniBank.Accounts` | Expose les routes de consultation des clients et comptes, de relevés et d'opérations de débit/crédit. Les données sont conservées en mémoire. |
| `MiniBank.Transfers` | Expose les routes de création et de consultation des virements. `TransferService` valide et traite les virements, et `InMemoryTransferStore` conserve l'historique en mémoire. |
| `MiniBank.FxRates` | Expose les devises et taux de change, ainsi que des routes d'administration du comportement de panne simulé. `SimulatedFxProvider` produit les données localement. |

## Point d'entrée et composants principaux

Le point d'entrée de l'exécution orchestrée est `MiniBank.AppHost/AppHost.cs` : il ajoute FxRates, Accounts, Transfers, Web.Legacy et Gateway à l'application distribuée. Transfers référence Accounts et FxRates ; Gateway référence les quatre autres applications et est configurée pour attendre Transfers.

Chaque application web démarre avec son propre `Program.cs` et `WebApplication.CreateBuilder`. Les applications Accounts, Transfers, FxRates, Gateway et Web.Legacy invoquent les extensions de `MiniBank.ServiceDefaults`. Les routes métiers sont enregistrées par des classes d'endpoints ; dans Transfers, celles-ci délèguent le traitement à `TransferService`.

La Gateway charge sa configuration YARP depuis `ReverseProxy` dans `appsettings.json`. Les destinations utilisent des adresses de découverte de services (`https+http://...`). Les clients HTTP typés de Transfers utilisent également la découverte de services pour joindre Accounts et FxRates.

## Flux principaux

### Navigateur et API

Le frontend appelle les chemins `/api/...` sur son origine. La Gateway route :

- `GET /api/customers/...` et `GET /api/accounts/...` vers Accounts ;
- `/api/transfers/...` vers Transfers ;
- `GET /api/fx/...` vers FxRates ;
- les autres chemins vers Web.Legacy.

Les opérations POST de débit et de crédit d'Accounts existent dans ce service, mais la configuration de la Gateway ne les route pas comme API publique.

### Création d'un virement

1. L'endpoint de Transfers reçoit la demande et appelle `TransferService`.
2. Le service vérifie le montant et les comptes, interroge Accounts pour obtenir les comptes source et cible, puis vérifie le plafond quotidien à partir de l'historique local des virements.
3. Si les devises diffèrent, il interroge FxRates pour obtenir un taux ; sinon, aucune consultation de taux n'est nécessaire.
4. Il calcule les frais et le montant à créditer, demande à Accounts le débit du compte source puis le crédit du compte cible.
5. Il ajoute ensuite le virement et, le cas échéant, la cotation au stockage en mémoire de Transfers.

Ces étapes sont des appels successifs entre services. TransferService traite le statut « solde insuffisant » du débit, mais ne vérifie pas le statut renvoyé par le crédit avant d'ajouter le virement. Une transaction distribuée, une compensation ou une garantie d'atomicité entre le débit, le crédit et l'historique n'est pas visible dans le code ; ce comportement reste à confirmer.

### Taux de change

FxRates délègue ses routes à `SimulatedFxProvider`, qui construit un payload JSON depuis des taux définis localement, le désérialise et peut simuler latence ou indisponibilité. Aucun appel réseau à un fournisseur externe de taux n'est visible dans le code ; l'utilisation effective d'un tel fournisseur reste à confirmer.

## Technologies et dépendances constatées

- **Plateforme serveur** : C# et .NET 10 (`net10.0`), ASP.NET Core et minimal APIs.
- **Orchestration et découverte** : Aspire AppHost (SDK de projet 13.6.5) et packages `Microsoft.Extensions.ServiceDiscovery`.
- **Routage** : YARP (`Yarp.ReverseProxy`) et `Microsoft.Extensions.ServiceDiscovery.Yarp`.
- **HTTP et résilience** : `HttpClient`, `Microsoft.Extensions.Http.Resilience` et Polly. Transfers configure également une politique spécifique pour les appels FxRates.
- **Observabilité** : OpenTelemetry pour les logs, traces et métriques, avec instrumentations ASP.NET Core, HTTP et runtime. L'exporteur OTLP n'est activé que si `OTEL_EXPORTER_OTLP_ENDPOINT` est renseigné ; la présence et la configuration d'un collecteur OTLP restent à confirmer à l'exécution.
- **Sérialisation** : `System.Net.Http.Json` pour les échanges HTTP et Newtonsoft.Json dans le simulateur FxRates.
- **Frontend** : AngularJS 1.8.3, jQuery 1.12.4 et Bootstrap 3.4.1, présents dans `wwwroot/lib`.
- **Stockage** : les stores d'Accounts et Transfers sont en mémoire ; aucune base de données n'est déclarée dans ces projets.

Les versions NuGet sont centralisées dans `Directory.Packages.props`. Les références et versions ci-dessus sont celles explicitement déclarées dans les fichiers du dépôt.

## Diagramme d'architecture

```mermaid
flowchart LR
    Browser["Navigateur"]
    Gateway["MiniBank.Gateway<br/>ASP.NET Core + YARP"]
    Web["MiniBank.Web.Legacy<br/>Frontend statique<br/>AngularJS 1.8.3"]
    Accounts["MiniBank.Accounts<br/>Clients, comptes<br/>Stockage en mémoire"]
    Transfers["MiniBank.Transfers<br/>Virements et historique<br/>Stockage en mémoire"]
    FxRates["MiniBank.FxRates<br/>API de taux"]
    FxSim["SimulatedFxProvider<br/>Taux et payload JSON locaux"]
    AppHost["MiniBank.AppHost<br/>Orchestration Aspire"]
    Defaults["MiniBank.ServiceDefaults<br/>Découverte, résilience,<br/>santé et OpenTelemetry"]
    Otlp["Collecteur OTLP<br/>(si configuré)"]

    Browser --> Gateway
    Gateway -->|API clients et comptes| Accounts
    Gateway -->|API virements| Transfers
    Gateway -->|API taux| FxRates
    Gateway -->|Autres chemins| Web
    Transfers -->|Lecture, débit et crédit| Accounts
    Transfers -->|Consultation de taux si devises différentes| FxRates
    FxRates --> FxSim

    AppHost -.->|Déclare et orchestre| Gateway
    AppHost -.-> Accounts
    AppHost -.-> Transfers
    AppHost -.-> FxRates
    AppHost -.-> Web

    Defaults -.-> Gateway
    Defaults -.-> Accounts
    Defaults -.-> Transfers
    Defaults -.-> FxRates
    Defaults -.-> Web
    Gateway -.->|Export conditionnel| Otlp
    Accounts -.->|Export conditionnel| Otlp
    Transfers -.->|Export conditionnel| Otlp
    FxRates -.->|Export conditionnel| Otlp
    Web -.->|Export conditionnel| Otlp
```
