export class AdminRoutes {
  public static readonly BASE_PATH = 'admin';

  public static readonly PARTIES = 'parties';
  public static readonly PHARMACIES = 'pharmacies';
  public static readonly CREATE_PHARMACY = 'pharmacies/create';
  public static readonly SYNC_PHARMACIES = 'pharmacies/sync';

  /**
   * @description
   * Useful for redirecting to module root-level routes.
   */
  public static routePath(route: string): string {
    return `/${AdminRoutes.BASE_PATH}/${route}`;
  }
}
