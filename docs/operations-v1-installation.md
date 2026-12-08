# Lot POS, Maintenance et Checklists — installation et validation

## État du lot

Trois premiers parcours sont développés dans le client Windows et l'API, avec tables PostgreSQL, autorisations et audit. Le catalogue passe de 32 à 35 entrées disponibles. Disponible signifie ici parcours fonctionnel documenté, sans certification production.

- [POS : commandes et préparation](modules/pos.md)
- [Maintenance : équipements et interventions](modules/technical-maintenance.md)
- [Checklists : contrôles et écarts](modules/checklists.md)

À la livraison de ce lot, le POS ne gérait ni paiement, ni facture, ni transfert au folio, ni impression physique. Depuis la migration `20261209000200_PosSettlement`, il encaisse en session de caisse et transfère au folio ; l'écriture comptable et l'impression matérielle restent hors périmètre (voir les limites de la [fiche POS](modules/pos.md)). Maintenance et Checklists ont leurs limites détaillées dans leurs fiches. Le contrôle d'unité dans les services concerne ces trois nouveaux modules ; les limites historiques des autres modules relevées lors de l'audit ne sont pas corrigées par ce lot.

## Mise en service sur une base choisie

Le développement et les tests ne modifient pas la base d'exploitation. Préparer une sauvegarde vérifiée et une fenêtre de mise à jour, puis :

1. Construire la solution en Release.
2. Configurer la connexion de migration vers la base choisie (`RAQMI_CONNECTION_STRING`, compte administrateur de migration, voir `DesignTimeRaqmiDbContextFactory`). Appliquer la migration `20261209000100_OperationsV1` avec l'outillage EF habituel.
3. Rejouer `deploy/postgres/create-app-role.sql` après migration : les schémas `pos`, `technical_maintenance` et `control` sont nouveaux. Suivre la procédure de déploiement existante pour le mot de passe du rôle applicatif, sans le placer dans les fichiers du dépôt.
4. Relancer l'initialisation de sécurité (`--seed-security`) pour créer les huit nouvelles permissions. L'administrateur système les reçoit ; les autres rôles doivent recevoir uniquement les permissions correspondant à leur travail dans Administration.
5. Redémarrer l'API et le client avec les nouveaux binaires. Se reconnecter pour obtenir les nouvelles permissions dans la session.
6. Tester sur deux unités : un utilisateur limité à A ne doit ni lister ni modifier les données de B. Vérifier les trois parcours et les droits de consultation/gestion avant ouverture aux opérateurs.

Les suppressions des tables du lot ne constituent pas une procédure de retour arrière sûre une fois des données saisies. Préférer une restauration contrôlée ou une migration corrective.

## Vérifications réalisées le 9 septembre 2026

- Suite complète : **1 305 réussites, 0 échec, 0 ignoré**, y compris PostgreSQL.
- PostgreSQL 18 de test isolé, port local dédié ; bases de tests créées par les fixtures, sans accès à la base d'exploitation.
- Migrations depuis zéro et N-1, absence de dérive du modèle, permissions des schémas, contraintes POS et maintenance, conflits de version.
- Parcours HTTP réels avec authentification, autorisations et base SQLite pour les tests d'API.
- Construction du client WPF et rendu à vide des trois écrans. Ce rendu vérifie le chargement et les onglets ; il ne remplace pas une recette opérateur ou un essai matériel.
- Contrôle des modules : 35/35 entrées disponibles correctement reliées. Aucun écran n'est déclaré Production Ready.

Le rapport de tests local se trouve dans `artifacts/operations-v1/tests/operations-v1.trx`. Les rendus à vide sont dans `artifacts/operations-v1/screens/`.
