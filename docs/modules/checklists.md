# Checklists de contrôle — V1

Les modèles appartiennent à une unité. Chaque exécution conserve une copie des questions, pour que l'historique du contrôle soit indépendant du modèle.

## Utilisation

1. Ouvrir **Qualité, Audit & Contrôle interne → Contrôle interne**.
2. Créer un modèle avec code unité, nom et une question par ligne. Une ligne préfixée par `?` est facultative ; les autres questions sont obligatoires.
3. Choisir le modèle et un lieu pour démarrer le contrôle.
4. Répondre Conforme, NonConforme ou NonApplicable. Une observation est obligatoire dans les deux derniers cas.
5. Clôturer lorsque tous les points obligatoires ont une réponse.
6. Traiter chaque écart avec une résolution documentée. La réponse d'origine reste NonConforme ; la résolution conserve auteur et date, même après clôture.

## Sécurité et traçabilité

Permissions `quality.checklist.read` et `quality.checklist.manage`. Le périmètre hôtelier filtre modèles et exécutions, y compris pour les accès par identifiant. Les révisions empêchent les écrasements concurrents. Un écart ne peut pas disparaître par remplacement de sa réponse par Conforme ; il doit être résolu.

## Limites

Pas de programmation récurrente, notification, photo, signature, affectation d'un responsable d'écart ou échéance de résolution dans ce lot. Les modèles se créent sans édition ultérieure ; les exécutions restent consultables. Il ne s'agit pas encore du module transverse Journal des anomalies.

## Validation

`OperationsV1EndpointTests` couvre réponses obligatoires, observations, clôture, résolution après clôture, conservation des traces, conflit de révision et refus inter-hôtels.
