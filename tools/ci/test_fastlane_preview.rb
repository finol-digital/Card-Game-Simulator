require 'minitest/autorun'

# Evaluate lane definitions without loading Fastlane or contacting a store.
class PreviewLaneFixture
  attr_reader :lanes, :uploads

  def initialize
    @lanes = {}
    @uploads = []
    instance_eval(File.read(File.expand_path('../../fastlane/Fastfile', __dir__)), 'Fastfile')
  end

  def platform(name)
    @platform = name
    yield
  end

  def desc(_description); end

  def lane(name, &block)
    @lanes[[@platform, name]] = block
  end

  def app_store_connect_api_key(**arguments)
    raise 'Missing credentials' if arguments.values.any?(&:empty?)
    { token: 'fixture' }
  end

  def upload_to_testflight(**arguments)
    @uploads << arguments
  end
end

class PreviewLaneTest < Minitest::Test
  def setup
    @values = {
      'APPSTORE_KEY_ID' => 'test-key', 'APPSTORE_ISSUER_ID' => 'test-issuer',
      'APPSTORE_P8' => 'test-key-content', 'IOS_BUNDLE_ID' => 'test.bundle',
      'IOS_IPA_PATH' => 'build/ios-package/CardGameSimulator.ipa',
      'MAC_BUILD_PATH' => '/build/StandaloneOSX', 'PROJECT_NAME' => 'Card Game Simulator',
      'MAC_BUNDLE_ID' => 'test.mac'
    }
    @original = @values.to_h { |key, _| [key, ENV[key]] }
    @values.each { |key, value| ENV[key] = value }
  end

  def teardown
    @original.each { |key, value| value ? ENV[key] = value : ENV.delete(key) }
  end

  def test_upload_uses_explicit_package_without_rebuilding
    fixture = PreviewLaneFixture.new
    fixture.lanes.fetch([:ios, :upload_beta]).call
    assert_equal 1, fixture.uploads.length
    assert_equal @values['IOS_IPA_PATH'], fixture.uploads[0][:ipa]
    assert_equal @values['IOS_BUNDLE_ID'], fixture.uploads[0][:app_identifier]
    assert_equal true, fixture.uploads[0][:skip_waiting_for_build_processing]
  end

  def test_missing_package_path_does_not_upload
    ENV.delete('IOS_IPA_PATH')
    fixture = PreviewLaneFixture.new
    assert_raises(KeyError) { fixture.lanes.fetch([:ios, :upload_beta]).call }
    assert_empty fixture.uploads
  end

  def test_mac_upload_uses_signed_installer
    fixture = PreviewLaneFixture.new
    fixture.lanes.fetch([:mac, :upload_beta]).call
    assert_equal 1, fixture.uploads.length
    upload = fixture.uploads.first
    assert_equal '/build/StandaloneOSX/Card Game Simulator.pkg', upload[:pkg]
    assert_equal 'osx', upload[:app_platform]
    assert_equal 'test.mac', upload[:app_identifier]
    assert_equal true, upload[:skip_waiting_for_build_processing]
  end
end
