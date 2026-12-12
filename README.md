# DocuFlow AI

Application web ASP.NET Core (Razor Pages, .NET 9) de gestion des achats et des factures fournisseurs :

1. **Articles** : catalogue des articles achetés.
2. **Bons de commande** : montants et quantités prévus.
3. **Réceptions** : quantités réellement livrées.
4. **Factures** : lecture OCR (Azure Document Intelligence), vérification humaine et rapprochement à trois pièces (commande, réception, facture).

L'administration permet de valider les écarts, de gérer les utilisateurs et de consulter le journal d'audit.

## Lancer le projet

Prérequis : .NET 9 SDK et SQL Server LocalDB (installé avec Visual Studio).

```powershell
cd DocuFlowAI
dotnet user-secrets set "Identity:BootstrapAdmin:Email" "admin@example.com"
dotnet user-secrets set "Identity:BootstrapAdmin:Password" "MotDePasse123"
dotnet user-secrets set "AzureDocumentIntelligence:Endpoint" "https://<votre-ressource>.cognitiveservices.azure.com/"
dotnet user-secrets set "AzureDocumentIntelligence:Key" "<votre-clé>"
dotnet ef database update
dotnet run
```

Les clés et mots de passe restent dans les secrets utilisateur : ils ne sont jamais enregistrés dans le dépôt.
