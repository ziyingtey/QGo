/**
 * Extends app.json with values that must not be committed.
 * The Google Maps key for native Android maps (react-native-maps) is read from the
 * EXPO_PUBLIC_GOOGLE_MAPS_KEY environment variable (local .env or an EAS environment variable).
 */
module.exports = ({ config }) => {
  const mapsKey = process.env.EXPO_PUBLIC_GOOGLE_MAPS_KEY;
  if (!mapsKey) return config;
  return {
    ...config,
    android: {
      ...config.android,
      config: {
        ...(config.android && config.android.config),
        googleMaps: { apiKey: mapsKey },
      },
    },
  };
};
