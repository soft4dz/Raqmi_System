# Fiscalité DGI et SIFEC — périmètre existant

L'écran Fiscalité expose les registres TVA, déclarations et opérations SIFEC du module existant. Il exige la permission `finance.fiscal.read` ; les actions ont leurs permissions propres dans FiscaliteEndpoints.

Le connecteur SIFEC fonctionne uniquement en simulation sandbox. Aucune transmission DGI de production n'est implémentée. Une acceptation sandbox ne prouve pas une déclaration réelle. Ce document rétablit la fiche de préparation manquante ; il ne certifie ni conformité réglementaire ni recette métier complète.

Les tests Fiscalite couvrent le comportement logiciel. La validation comptable et réglementaire et les essais de l'écran restent à réaliser avant exploitation.

## Droit de timbre de quittance (P1-3)

Le barème du droit de timbre sur les règlements en espèces (Code du timbre, art. 100-I, modifié par l'art. 46 LF 2025 : 1 DA, 1,5 DA ou 2 DA par tranche de 100 DA selon le palier, exonération jusqu'à 300 DA, minimum 5 DA, sans plafond ; paiements électroniques exonérés par l'art. 258 quinquies) est un paramètre du module Fiscalité : table `fiscalite.stamp_duty_schedule` (ligne unique, `StampDutySchedule`), routes `GET /api/v1/fiscalite/droit-de-timbre`, `GET /api/v1/fiscalite/droit-de-timbre/simulation?montant=` (`finance.fiscal.read`) et `PUT /api/v1/fiscalite/droit-de-timbre` (`settings.write`). Sans ligne enregistrée, le barème LF 2025 s'applique. Le droit est appliqué par la Facturation (voir `facturation-clients.md`, « Droit de timbre ») ; il **n'est pas de la TVA** et n'est jamais écrit au registre TVA ventes. Ni écriture comptable ni déclaration du droit collecté ne sont produites ici ; la règle et ses lectures sont à faire valider par un expert-comptable (liste dans `facturation-clients.md`). Tests : `StampDutyTests`, `StampDutyBillingTests`.
