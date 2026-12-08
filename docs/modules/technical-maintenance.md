# Maintenance et interventions — V1

Ce module gère les équipements d'un hôtel et les interventions correctives ou préventives. Il est distinct du module système de sauvegardes.

## Utilisation

1. Ouvrir **Maintenance & Patrimoine → Maintenance**.
2. Ajouter un équipement avec code unité, code équipement, nom et emplacement.
3. Facultativement, définir ensemble une périodicité en jours et une prochaine échéance.
4. Sélectionner un équipement, passer à Interventions, saisir la description, la priorité et l'échéance puis signaler.
5. Affecter un technicien, démarrer puis terminer avec un compte rendu obligatoire. Une annulation exige un motif.
6. La fin d'une intervention préventive recalcule l'échéance à partir de la date de réalisation et de la périodicité. Le résumé affiche les équipements arrivés à échéance.

## Règles

Les permissions `maintenance.intervention.read` et `maintenance.intervention.manage` séparent consultation et gestion. Les listes sans filtre et les opérations par identifiant respectent le périmètre hôtelier. Les versions protègent contre l'écrasement d'une intervention modifiée entretemps. Un équipement ne peut avoir qu'une intervention préventive ouverte, y compris face à des créations concurrentes.

## Limites

Le technicien est saisi par son nom, sans lien automatique au dossier RH. Les échéances sont consultables ; il n'y a pas de notification ni de génération automatique d'intervention. Les pièces détachées, coûts, contrats prestataires et immobilisations restent hors périmètre. Les équipements se créent et leur programme préventif se modifie ; l'édition complète du référentiel viendra ensuite.

## Validation

`OperationsV1EndpointTests` couvre affectation, transitions, compte rendu obligatoire, échéance préventive, conflit de version et refus inter-hôtels. Une recette utilisateur des écrans reste nécessaire avant déploiement.
